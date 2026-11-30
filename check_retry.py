#!/usr/bin/env python3
from http.server import HTTPServer
import subprocess
import sys
from threading import Thread
from urllib.error import HTTPError
from unittest.mock import patch

import bridge


def main(command):
    load_feed = bridge.load_feed
    requests = 0

    def counted_feed():
        nonlocal requests
        requests += 1
        return load_feed()

    def fetch(kind, state):
        if requests == 2 and kind == "pr" and state == "closed":
            raise HTTPError(bridge.ENDPOINT, 403, "quota de test", None, None)
        if state == "closed":
            return []
        is_pull = kind == "pr"
        count = 1 if is_pull else (9 if requests == 1 else 2)
        start = (800 if requests == 1 else 900) + (100 if is_pull else 0)
        path = "pull" if is_pull else "issues"
        items = []
        for number in range(start, start + count):
            item = {
                "html_url": f"https://github.com/{bridge.REPO}/{path}/{number}",
                "number": number,
                "state": state,
                "title": f"{kind} de test {number}",
                "user": None,
                "labels": [],
                "created_at": "2026-01-01",
                "updated_at": "2026-01-02",
            }
            if is_pull:
                item["pull_request"] = {"merged_at": None}
            items.append(bridge.feed_item(item, kind, state))
        return items

    with patch.object(bridge, "load_feed", counted_feed), patch.object(bridge, "fetch", fetch), \
            HTTPServer(("127.0.0.1", 0), bridge.FeedHandler) as server:
        thread = Thread(target=server.serve_forever)
        thread.start()
        try:
            subprocess.run([*command, str(server.server_port), "--check-retry"], check=True, timeout=30)
            if requests != 3:
                raise AssertionError(f"3 requetes attendues, {requests} recues")
        finally:
            server.shutdown()
            thread.join()


if __name__ == "__main__":
    main(sys.argv[1:])
