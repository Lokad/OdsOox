"""Regenerate original MIT-licensed analytic fonts with development-only FontTools 4.66.1."""

import argparse
import hashlib
import json
from pathlib import Path

import fontTools
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("output", type=Path)
output = parser.parse_args().output.resolve()
output.mkdir(parents=True, exist_ok=True)

# Each variant gives the same character a visibly distinct original outline.
variants = [
    ("Regular", 400, False, [(100, 100), (700, 100), (700, 800), (100, 800)]),
    ("Bold", 700, False, [(100, 100), (800, 100), (450, 800)]),
    ("Italic", 400, True, [(100, 450), (450, 100), (800, 450), (450, 800)]),
    ("BoldItalic", 700, True, [
        (300, 100), (600, 100), (600, 300), (800, 300), (800, 600), (600, 600),
        (600, 800), (300, 800), (300, 600), (100, 600), (100, 300), (300, 300),
    ]),
]
rows = []
for style, weight, italic, outline in variants:
    font = FontBuilder(1000, isTTF=True)
    font.setupGlyphOrder([".notdef", "space", "A"])
    font.setupCharacterMap({32: "space", 65: "A"})
    glyphs = {}
    for name in [".notdef", "space", "A"]:
        pen = TTGlyphPen(None)
        if name == "A":
            pen.moveTo(outline[0])
            for point in outline[1:]:
                pen.lineTo(point)
            pen.closePath()
        glyphs[name] = pen.glyph()
    font.setupGlyf(glyphs)
    font.setupHorizontalMetrics({".notdef": (1000, 0), "space": (500, 0), "A": (1000, 100)})
    font.setupHorizontalHeader(ascent=800, descent=-200)
    font.setupNameTable({
        "copyright": "MIT; original analytic OdsOox fixture glyphs.",
        "familyName": "OdsOox Fixture",
        "styleName": style,
        "uniqueFontIdentifier": "OdsOoxFixture-" + style + "-1",
        "fullName": "OdsOox Fixture " + style,
        "psName": "OdsOoxFixture-" + style,
        "version": "Version 1.000",
    })
    selection = (1 if italic else 0) | (32 if weight == 700 else 0) | (64 if weight == 400 and not italic else 0)
    font.setupOS2(
        sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200,
        usWeightClass=weight, fsType=0, fsSelection=selection,
    )
    font.setupPost(italicAngle=-12 if italic else 0)
    font.setupMaxp()
    font.font["head"].macStyle = (1 if weight == 700 else 0) | (2 if italic else 0)
    font.font["head"].created = font.font["head"].modified = 2082844800
    font.font.recalcTimestamp = False
    path = output / ("OdsOoxFixture-" + style + ".ttf")
    font.save(path)
    rows.append({
        "style": style, "weight": weight, "italic": italic, "name": path.name,
        "bytes": path.stat().st_size, "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
    })

print(json.dumps({"fontTools": fontTools.__version__, "license": "MIT; original analytic glyphs", "fonts": rows}, indent=2))
