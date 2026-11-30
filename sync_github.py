#!/usr/bin/env python3
import argparse
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import sys
import tempfile
import unicodedata
from urllib.error import HTTPError
from urllib.parse import urlencode, urlsplit
from urllib.request import Request, urlopen


ENDPOINT = "https://api.github.com/search/issues"
ACCOUNT = re.compile(r"[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?")
TRANSLATION = str.maketrans({
    "\u2018": "'", "\u2019": "'", "\u201c": '"', "\u201d": '"',
    "\u2013": "-", "\u2014": "-", "\u2026": "...", "\u0153": "oe", "\u0152": "OE",
})


def display_text(text, limit):
    normalized = unicodedata.normalize("NFC", text).translate(TRANSLATION)
    compact = " ".join(normalized.split())
    supported = "".join(
        char if 32 <= ord(char) <= 126 or 161 <= ord(char) <= 255 else "?"
        for char in compact
    )
    return supported if len(supported) <= limit else supported[:limit - 3].rstrip() + "..."


def search(account, kind, state):
    query = urlencode({
        "q": f"is:public involves:{account} is:{kind} is:{state}",
        "sort": "updated",
        "order": "desc",
        "per_page": 20,
    })
    request = Request(f"{ENDPOINT}?{query}", headers={
        "Accept": "application/vnd.github+json",
        "User-Agent": "GitHubZune-Snapshot",
        "X-GitHub-Api-Version": "2022-11-28",
    })
    with urlopen(request, timeout=15) as result:
        response = json.load(result)
    if response["incomplete_results"]:
        raise ValueError(f"GitHub a renvoy\u00e9 une recherche incompl\u00e8te : {kind}, {state}.")
    return response["items"]


def snapshot(account):
    stamp = datetime.now(timezone.utc).date().isoformat()
    rows = []
    for kind in ("issue", "pr"):
        for state in ("open", "closed"):
            for item in search(account, kind, state):
                repo = urlsplit(item["repository_url"]).path.removeprefix("/repos/")
                pull = item.get("pull_request")
                if item["state"] != state or (pull is not None) != (kind == "pr"):
                    raise ValueError(f"R\u00e9sultat inattendu : {repo} #{item['number']}.")
                label = "PR" if kind == "pr" else "Issue"
                if state == "open":
                    label += " ouverte"
                elif pull and pull.get("merged_at"):
                    label += " fusionn\u00e9e"
                else:
                    label += " ferm\u00e9e"
                user = item.get("user")
                author = "@" + user["login"] if user else "Auteur inconnu"
                values = [
                    label,
                    f"{repo} #{item['number']}",
                    display_text(item["title"], 180) or "Sans titre",
                    display_text(author, 48),
                    item["updated_at"][:10],
                    display_text(item.get("body") or "", 310) or "Aucune description.",
                ]
                fields = [str(kind == "pr").lower(), str(state == "open").lower()]
                fields.extend(json.dumps(value, ensure_ascii=True) for value in values)
                rows.append("            new FeedItem(" + ", ".join(fields) + ")")
    entries = ",\n".join(rows)
    return f"""// Produit par sync_github.py.
namespace GitHubZune
{{
    internal static class Snapshot
    {{
        internal const string Scope = "@{account}";
        internal const string Stamp = "{stamp}";
        internal static readonly FeedItem[] Items = new FeedItem[]
        {{
{entries}
        }};
    }}
}}
"""


def save(path, content):
    temporary = None
    try:
        with tempfile.NamedTemporaryFile(
            mode="w", encoding="ascii", dir=path.parent, delete=False
        ) as output:
            temporary = Path(output.name)
            output.write(content)
        os.replace(temporary, path)
    finally:
        if temporary is not None:
            temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description="Mettre \u00e0 jour le flux GitHub public pour Zune HD.")
    parser.add_argument("--compte", required=True, help="Identifiant GitHub sans @.")
    parser.add_argument("--sortie", type=Path, default=Path(__file__).with_name("Snapshot.cs"),
                        help="Chemin du fichier Snapshot.cs \u00e0 remplacer.")
    args = parser.parse_args()
    if not ACCOUNT.fullmatch(args.compte) or "--" in args.compte:
        parser.error("--compte doit \u00eatre un identifiant GitHub valide, sans @.")

    try:
        content = snapshot(args.compte)
        save(args.sortie, content)
    except HTTPError as error:
        print(f"GitHub : HTTP {error.code} ({error.reason}). "
              "Si le quota est atteint, r\u00e9essayez plus tard.", file=sys.stderr)
        return 1
    except (OSError, ValueError, KeyError) as error:
        print(f"Mise \u00e0 jour impossible : {error}", file=sys.stderr)
        return 1
    print(f"Flux mis \u00e0 jour dans {args.sortie}. Recompilez et red\u00e9ployez sur le Zune.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
