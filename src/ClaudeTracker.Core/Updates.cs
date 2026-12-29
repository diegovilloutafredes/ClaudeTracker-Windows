using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Math.EC.Rfc8032;

namespace ClaudeTracker.Core;

/// <summary>A newer version discovered via the GitHub Releases API.</summary>
/// <param name="DownloadUrl">
/// The installer asset. Null unless the release also carries the installer's signature: an
/// unsigned installer is offered only as a manual download from the release page.
/// </param>
/// <param name="SignatureUrl">The installer's detached Ed25519 signature, set with <paramref name="DownloadUrl"/>.</param>
public sealed record UpdateInfo(string Version, Uri ReleaseUrl, Uri? DownloadUrl, Uri? SignatureUrl = null);

/// <summary>What <see cref="Updates.JudgeSetup"/> makes of a downloaded setup.</summary>
public enum SetupVerdict
{
    /// <summary>Signed by the release key, and newer than this copy.</summary>
    Run,
    /// <summary>Not signed by the release key. Never run; counts as a failed install.</summary>
    SignatureInvalid,
    /// <summary>Genuine, but not newer than this copy: the release's file changed after it was found.</summary>
    NotNewer,
}

/// <summary>How an update check ended, for the line beside "Check for Updates" (CT-014).</summary>
public sealed record UpdateCheck
{
    /// <summary>
    /// False when the check brought no list of releases: no connection, no answer in time, a
    /// status other than 200, or an answer with no release in it, such as an error page.
    /// </summary>
    public bool Succeeded { get; }

    public DateTimeOffset EndedAt { get; }

    /// <summary>True when the button started it: a screen reader is told that answer and no other.</summary>
    public bool ByHand { get; }

    /// <param name="releaseDates">
    /// As <see cref="Updates.ParseGitHubReleases"/> read them, empty when no answer came: every
    /// release has a date, so without one there was no release.
    /// </param>
    public UpdateCheck(IReadOnlyList<DateTimeOffset> releaseDates, DateTimeOffset endedAt, bool byHand)
    {
        Succeeded = releaseDates.Count > 0;
        EndedAt = endedAt;
        ByHand = byHand;
    }
}

/// <summary>
/// The pure half of the in-app update flow — the Windows twins of the helpers in the macOS app's
/// UpdateService.swift, sharing its signing key.
/// </summary>
public static partial class Updates
{
    /// <summary>
    /// The release asset the Windows app installs from, on the Windows repo's own releases.
    /// Matched by exact name, never by extension, so no other file on a release can be taken
    /// for the installer.
    /// </summary>
    public const string InstallerAssetName = "ClaudeTracker-Setup.exe";

    /// <summary>
    /// Public half of the release-signing key, whose private half lives only in the maintainer's
    /// Keychain (<c>scripts/update-signing.swift</c>). The same key signs the Mac zip. Compiled
    /// in rather than read from a file beside the executable: a tampered install is exactly what
    /// it defends against.
    /// </summary>
    public static ReadOnlySpan<byte> SigningPublicKey => Convert.FromBase64String("rnHlUrHGhtrUIQAgZxvIHG5vO1kvTZNxRDR+KTFmcIg=");

    /// <summary>
    /// This app's releases, newest first: the Windows repo's, never the Mac repo's. The Mac
    /// app reads its own repo the same way.
    /// </summary>
    public const string ReleasesUrl = "https://api.github.com/repos/diegovilloutafredes/ClaudeTracker-Windows/releases?per_page=10";

    /// <summary>
    /// How the app runs a setup it downloaded: no window, no question, no restart of Windows,
    /// and <c>AppArgs</c>, which the setup hands to the app it starts when it is done — so an
    /// update comes back without showing anything.
    /// </summary>
    public const string SilentInstallArguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /AppArgs=--background";

    /// <summary>
    /// Installs of one release that auto-install sets off before it stops. On the Mac these
    /// are counted as they fail; here as they start (<see cref="InstallAttempts"/>).
    /// </summary>
    public const int MaxAutoInstallAttempts = 3;

    /// <summary>Seconds between "an update was found" and its install starting: time to switch auto-install off.</summary>
    public const int AutoInstallCountdownSeconds = 10;

    /// <summary>The line under "Auto-install updates": how often the app checks.</summary>
    public static string CheckIntervalLabel(double intervalSeconds)
    {
        var hours = Math.Round(intervalSeconds / 3600, MidpointRounding.AwayFromZero);
        return hours < 24
            ? L.F("Checks every ~%dh — on launch and wake", (int)hours)
            : L.F("Checks every ~%dd — on launch and wake", Math.Max(1, (int)Math.Round(hours / 24, MidpointRounding.AwayFromZero)));
    }

    /// <summary>
    /// The line beside "Check for Updates" (CT-014): what the check found and the minute it
    /// ended, with the date once that was another day.
    /// </summary>
    public static string UpdateCheckText(UpdateCheck check, DateTimeOffset now, bool use24Hour,
                                         TimeZoneInfo? timeZone = null, CultureInfo? culture = null)
    {
        // Cut to the minute here: ResetTimeText rounds to the nearest, which can be ahead of the clock.
        var ended = check.EndedAt.ToUniversalTime();
        var minute = new DateTimeOffset(ended.Ticks - ended.Ticks % TimeSpan.TicksPerMinute, TimeSpan.Zero);
        var time = TimeText.ResetTimeText(minute, now, use24Hour, includeDate: true, timeZone, culture);
        return check.Succeeded ? L.F("Up to date. Last checked: %@", time) : L.F("Couldn't check. Last tried: %@", time);
    }

    /// <summary>
    /// The version a setup file carries, from the three numbers Windows reads out of it.
    /// Compared with the running version before a downloaded setup is run: the release was
    /// found up to a day earlier, and its file could have been replaced since.
    /// </summary>
    public static string SetupVersion(int major, int minor, int build) => $"{major}.{minor}.{build}";

    /// <summary>
    /// Whether a downloaded setup may be run: signed by the key compiled into the app, and a
    /// newer version than the copy that is running. The signature comes first — nothing a
    /// file says about itself counts until the file is known to be the maintainer's.
    /// </summary>
    /// <param name="setupVersion">
    /// Reads the version out of the file. Asked only once the signature has verified: until
    /// then the file is a stranger's, and is not even to be parsed for what it says it is.
    /// </param>
    public static SetupVerdict JudgeSetup(ReadOnlySpan<byte> setup, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> publicKey,
                                          Func<string> setupVersion, string currentVersion)
    {
        if (!VerifyUpdateSignature(setup, signature, publicKey)) return SetupVerdict.SignatureInvalid;
        return IsNewerVersion(setupVersion(), currentVersion) ? SetupVerdict.Run : SetupVerdict.NotNewer;
    }

    /// <summary>
    /// Free space the app wants on its own drive before it fetches an update: the download and
    /// the installed app over again, with room to spare. A setup that runs out of room stops
    /// after it has closed the app, and can leave it half replaced.
    /// </summary>
    public const long FreeSpaceToInstallBytes = 300L * 1024 * 1024;

    /// <summary>The largest setup the app will download: ten times today's. A list that offers more is not this app's.</summary>
    public const long LargestSetupBytes = 600L * 1024 * 1024;

    /// <summary>
    /// Seconds a download may go without a single byte arriving before it is given up. Not a
    /// limit on the whole download: that would refuse a slow connection every time.
    /// </summary>
    public const int DownloadStallSeconds = 60;

    /// <summary>
    /// Seconds after a check on waking that could not reach the list before it is made once
    /// more: Windows says the PC is back before the network is.
    /// </summary>
    public const int WakeRetrySeconds = 60;

    /// <summary>
    /// Whether an address from a release may be handed to Windows to open. Windows opens
    /// whatever it is given — a file, a program, another app's own kind of link — so only a
    /// web address passes: "Download" must never be able to run something.
    /// </summary>
    public static bool IsWebLink(Uri? address) =>
        address is { IsAbsoluteUri: true } && (address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp);

    [GeneratedRegex(@"^\d+(\.\d+)*$")]
    private static partial Regex PlainVersion();

    /// <summary>
    /// True when <paramref name="remote"/> is a higher version than <paramref name="current"/>.
    /// Digit runs compare as numbers, so "1.10.0" &gt; "1.9.0".
    /// </summary>
    public static bool IsNewerVersion(string remote, string current) => CompareNumeric(remote, current) > 0;

    /// <summary>Ordinal comparison in which runs of digits compare by numeric value.</summary>
    internal static int CompareNumeric(string a, string b)
    {
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsAsciiDigit(a[i]) && char.IsAsciiDigit(b[j]))
            {
                int startA = i, startB = j;
                while (i < a.Length && char.IsAsciiDigit(a[i])) i++;
                while (j < b.Length && char.IsAsciiDigit(b[j])) j++;
                var runA = a.AsSpan(startA, i - startA).TrimStart('0');
                var runB = b.AsSpan(startB, j - startB).TrimStart('0');
                if (runA.Length != runB.Length) return runA.Length < runB.Length ? -1 : 1;
                var order = runA.SequenceCompareTo(runB);
                if (order != 0) return order < 0 ? -1 : 1;
            }
            else
            {
                if (a[i] != b[j]) return a[i] < b[j] ? -1 : 1;
                i++;
                j++;
            }
        }
        return (a.Length - i).CompareTo(b.Length - j);
    }

    /// <summary>
    /// Parses the GitHub <c>releases?per_page=N</c> JSON payload.
    ///
    /// Returns the newest stable release as an <see cref="UpdateInfo"/> when it is strictly newer
    /// than <paramref name="currentVersion"/> (null otherwise), plus all <c>published_at</c>
    /// dates for the adaptive check interval. A malformed payload (e.g. GitHub's rate-limit
    /// error object instead of an array) yields <c>(null, [])</c>.
    /// </summary>
    public static (UpdateInfo? Update, IReadOnlyList<DateTimeOffset> ReleaseDates) ParseGitHubReleases(
        string json, string currentVersion, string assetName = InstallerAssetName)
    {
        JsonDocument document;
        try { document = JsonDocument.Parse(json); }
        catch (JsonException) { return (null, []); }
        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Array) return (null, []);
            var releases = document.RootElement.EnumerateArray().ToList();
            // Anything but a list of release objects is not the payload this expects.
            if (releases.Any(r => r.ValueKind != JsonValueKind.Object)) return (null, []);

            // GitHub sends whole seconds; a date in any other shape is left out, as on the Mac.
            var dates = releases
                .Select(r => IsoDate.Parse(Lenient.String(r, "published_at"), allowFraction: false))
                .OfType<DateTimeOffset>()
                .ToList();

            static string Version(JsonElement release)
            {
                var tag = Lenient.String(release, "tag_name") ?? "";
                return tag.StartsWith('v') ? tag[1..] : tag;
            }

            // Pre-releases and drafts must never reach auto-update users — a beta published for
            // testing would otherwise install itself within a day. A tag that is not a plain
            // dotted version is passed over the same way: it is not a release of this app, and
            // compared as text it would read as "newer" by its first letter.
            var latest = releases.FirstOrDefault(r =>
                Lenient.Bool(r, "prerelease") != true && Lenient.Bool(r, "draft") != true && PlainVersion().IsMatch(Version(r)));
            if (latest.ValueKind != JsonValueKind.Object
                || Lenient.String(latest, "html_url") is not { } htmlUrl
                || !Uri.TryCreate(htmlUrl, UriKind.Absolute, out var releaseUrl)) return (null, dates);

            var remote = Version(latest);
            if (!IsNewerVersion(remote, currentVersion)) return (null, dates);

            Uri? AssetUrl(string name)
            {
                if (!latest.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
                foreach (var asset in assets.EnumerateArray())
                {
                    // Only a web address is a file to fetch. Any other kind (a path, "file:")
                    // counts as no file at all, and the release is offered as a link.
                    if (asset.ValueKind == JsonValueKind.Object && Lenient.String(asset, "name") == name
                        && Uri.TryCreate(Lenient.String(asset, "browser_download_url"), UriKind.Absolute, out var url)
                        && IsWebLink(url)) return url;
                }
                return null;
            }
            // In-app install needs the installer's signature; without one the release page is the only path.
            if (AssetUrl(assetName) is not { } installer || AssetUrl(assetName + ".sig") is not { } signature)
            {
                return (new UpdateInfo(remote, releaseUrl, null), dates);
            }
            return (new UpdateInfo(remote, releaseUrl, installer, signature), dates);
        }
    }

    /// <summary>
    /// <paramref name="update"/> without its in-app install when it is the release whose
    /// signature was rejected this session: Install would only fail the same way, so the UI
    /// falls back to the release page's Download link.
    /// </summary>
    public static UpdateInfo InstallableUpdate(UpdateInfo update, string? signatureRejectedVersion) =>
        update.Version == signatureRejectedVersion ? new UpdateInfo(update.Version, update.ReleaseUrl, null) : update;

    /// <summary>
    /// True when <paramref name="signature"/> is a valid Ed25519 signature of
    /// <paramref name="data"/> by the raw 32-byte <paramref name="publicKey"/>. Malformed keys
    /// or signatures are simply invalid.
    /// </summary>
    public static bool VerifyUpdateSignature(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature, ReadOnlySpan<byte> publicKey)
    {
        if (signature.Length != Ed25519.SignatureSize || publicKey.Length != Ed25519.PublicKeySize) return false;
        try
        {
            var message = data.ToArray();
            return Ed25519.Verify(signature.ToArray(), 0, publicKey.ToArray(), 0, message, 0, message.Length);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// The failure count after one more failed install of <paramref name="version"/>, given the
    /// persisted record: counting restarts when a different release fails.
    /// </summary>
    public static int InstallFailureCount(string version, string failedVersion, int previousCount) =>
        (version == failedVersion ? previousCount : 0) + 1;

    /// <summary>
    /// How many installs of <paramref name="version"/> have been set off, from the saved
    /// record. The record holds one release at a time: another release starts from nothing,
    /// or three failures of one release would keep every later one from installing itself.
    /// </summary>
    public static int InstallAttempts(string version, string attemptedVersion, int attemptedCount) =>
        version == attemptedVersion ? Math.Max(attemptedCount, 0) : 0;

    /// <summary>
    /// Whether the next update check should retry the install automatically. Past the cap a
    /// failure is treated as permanent: retrying would show a toast and redownload on every
    /// check and wake, forever.
    /// </summary>
    public static bool ShouldRetryAutoInstall(int failures) => failures < MaxAutoInstallAttempts;

    /// <summary>
    /// An adaptive update-check interval, in seconds, from recent release dates: half the average
    /// gap between releases, clamped to [4h, 24h]. Falls back to 12h with fewer than two dates
    /// or no positive gaps.
    /// </summary>
    public static double AdaptiveCheckInterval(IEnumerable<DateTimeOffset> dates)
    {
        const double fallback = 12 * 3600;
        var sorted = dates.OrderByDescending(d => d).ToList();
        if (sorted.Count < 2) return fallback;
        var gaps = new List<double>();
        for (var i = 0; i < sorted.Count - 1; i++)
        {
            var gap = (sorted[i] - sorted[i + 1]).TotalSeconds;
            if (gap > 0) gaps.Add(gap);
        }
        if (gaps.Count == 0) return fallback;
        return Math.Max(4 * 3600, Math.Min(24 * 3600, gaps.Average() * 0.5));
    }
}
