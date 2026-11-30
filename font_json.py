import json, sys, xml.etree.ElementTree as ET
# Usage: python3 font_json.py File.spritefont [substitute face for the emulator]
a = ET.parse(sys.argv[1]).getroot().find("Asset")
print(json.dumps({"face": sys.argv[2] if len(sys.argv) > 2 else a.findtext("FontName"),
                  "size": float(a.findtext("Size")),
                  "ranges": [[ord(r.findtext("Start")), ord(r.findtext("End"))]
                             for r in a.findall("CharacterRegions/CharacterRegion")]}))
