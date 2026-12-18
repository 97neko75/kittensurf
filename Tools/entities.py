"""Regenerate the HTML named character reference data using Python 3."""
from html.entities import html5
from pathlib import Path

target = Path(__file__).resolve().parents[1] / "Engine" / "Named.txt"
with target.open("w", encoding="ascii", newline="\n") as output:
    for name, value in sorted(html5.items()):
        print(name, *(ord(char) for char in value), file=output)
