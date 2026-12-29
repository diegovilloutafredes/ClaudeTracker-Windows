"""A release feed that answers as it is told, to see the line a finished update check leaves
beside "Check for Updates" in Settings (CT-014).

  python answer-feed.py          serves http://127.0.0.1:38920/releases.json (stop feed.ps1 first: same port)

Start the app against it (a copy from a build folder will do: nothing here is installed):

  ClaudeTracker.exe --update-feed http://127.0.0.1:38920/releases.json

Then change what it answers while the app runs, by fetching one of these, and press "Check
for Updates" (automation id CheckUpdatesButton) after each:

  /answer/list     a list with nothing newer than any copy (v0.0.1)     "Up to date. Last checked: 14:13"
  /answer/403      GitHub's rate-limit answer, with status 403           "Couldn't check. Last tried: 14:13"
  /answer/page     a web page with status 200, as a network's sign-in    "Couldn't check. Last tried: 14:13"
  /answer/empty    a list with no release in it                          "Couldn't check. Last tried: 14:13"

and stop it for "no server": "Couldn't check" again. The line is the text UpdateCheckCaption.

Expect in the log: nothing for the list; "update check failed: HTTP 403"; "update check
failed: no release in the answer" for the page and for the empty list; and with no server a
line that says the connection was refused. The first check comes by itself ten seconds
after the launch, and leaves the line too. Run the skill's `listen` while pressing: it must
print the line after a press, and nothing after a check the app made by itself.

The app works its check interval out of the dates it is given, and saves it: one release
here makes that 12 hours. The next check against the real list puts it back.
What it is asked goes to stderr.
"""
import http.server
import json

PORT = 38920
BASE = f"http://127.0.0.1:{PORT}"
RELEASES = [{
    "tag_name": "v0.0.1", "html_url": f"{BASE}/release.html", "prerelease": False, "draft": False,
    "published_at": "2026-10-03T12:00:00Z", "assets": [],
}]
ANSWERS = {
    "list": (200, "application/json", json.dumps(RELEASES)),
    "403": (403, "application/json", json.dumps({"message": "API rate limit exceeded", "documentation_url": "https://docs.github.com"})),
    "page": (200, "text/html", "<html><body><h1>Sign in to this network</h1></body></html>"),
    "empty": (200, "application/json", "[]"),
}
answer = "list"


class Handler(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        global answer
        if self.path.startswith("/answer/"):
            asked = self.path[len("/answer/"):]
            if asked in ANSWERS:
                answer = asked
            self.send(200 if asked in ANSWERS else 404, "text/plain", f"answering: {answer}\n")
        elif self.path == "/releases.json":
            self.send(*ANSWERS[answer])
        else:
            self.send(404, "text/plain", "not here\n")

    def send(self, status, kind, text):
        body = text.encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", kind + "; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)


if __name__ == "__main__":
    http.server.HTTPServer(("127.0.0.1", PORT), Handler).serve_forever()
