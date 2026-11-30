#!/usr/bin/env python3
import argparse
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
import sys
from urllib.parse import urlencode
from urllib.request import Request, urlopen

from sync_github import ENDPOINT, display_text


REPO = "AxaFrance/design-system"
GROUPS = (("issue", "open"), ("issue", "closed"), ("pr", "open"), ("pr", "closed"))


def fetch(kind, state):
    query = urlencode({
        "q": f"repo:{REPO} is:public is:{kind} is:{state}",
        "sort": "updated",
        "order": "desc",
        "per_page": 20,
    })
    request = Request(f"{ENDPOINT}?{query}", headers={
        "Accept": "application/vnd.github+json",
        "User-Agent": "GitHubZune-Canopee-Bridge",
        "X-GitHub-Api-Version": "2022-11-28",
    })
    with urlopen(request, timeout=10) as response:
        payload = json.load(response)
    if payload["incomplete_results"]:
        raise ValueError(f"Recherche incomplete : {kind}, {state}")
    return [feed_item(item, kind, state) for item in payload["items"]]


def feed_item(item, kind, state):
    pull = item.get("pull_request")
    is_pull = kind == "pr"
    is_open = state == "open"
    number = item["number"]
    path = "pull" if is_pull else "issues"
    expected = f"https://github.com/{REPO}/{path}/{number}"
    if (item["html_url"].casefold() != expected.casefold()
            or item["state"] != state or (pull is not None) != is_pull):
        raise ValueError(f"Resultat inattendu : {kind}, {state}, #{number}")

    merged = pull.get("merged_at") if pull else None
    status = ("PR" if is_pull else "Issue") + (
        " ouverte" if is_open else " fusionn\u00e9e" if merged else " ferm\u00e9e"
    )
    overview = f"Cr\u00e9\u00e9e le {item['created_at'][:10]}."
    if merged:
        overview += f" Fusionn\u00e9e le {merged[:10]}."
    elif item.get("closed_at"):
        overview += f" Ferm\u00e9e le {item['closed_at'][:10]}."
    labels = [label["name"] for label in item["labels"]]
    if labels:
        overview += " \u00c9tiquettes : " + ", ".join(labels) + "."
    user = item.get("user")
    return {
        "isPullRequest": is_pull,
        "isOpen": is_open,
        "status": status,
        "reference": f"{REPO} #{number}",
        "title": display_text(item["title"].replace("\u2022", "/"), 180) or "Sans titre",
        "author": display_text("@" + user["login"], 48) if user else "Auteur inconnu",
        "updated": item["updated_at"][:10],
        "excerpt": display_text(overview, 310),
    }


def load_feed():
    with ThreadPoolExecutor(max_workers=len(GROUPS)) as executor:
        results = [executor.submit(fetch, kind, state) for kind, state in GROUPS]
        items = [item for result in results for item in result.result()]
    return {
        "syncedAt": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "items": items,
    }


class FeedHandler(BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path != "/feed":
            self.send_error(404)
            return
        try:
            data = load_feed()
        except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
            self.log_error("GitHub : %s", error)
            self.send_error(502, "GitHub feed unavailable")
            return
        body = json.dumps(data, ensure_ascii=False).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(body)


def main():
    parser = argparse.ArgumentParser(description="Passerelle locale Canop\u00e9e pour Dorado")
    parser.add_argument("--port", type=int, default=8765)
    args = parser.parse_args()
    if not 1 <= args.port <= 65535:
        parser.error("--port doit \u00eatre compris entre 1 et 65535")
    with HTTPServer(("127.0.0.1", args.port), FeedHandler) as server:
        print(f"Canop\u00e9e : http://127.0.0.1:{server.server_port}/feed", flush=True)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            print("\nPasserelle arr\u00eat\u00e9e.", file=sys.stderr)


if __name__ == "__main__":
    main()
