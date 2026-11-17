"""Regenerate original MIT-licensed analytic fonts with development-only FontTools 4.66.1."""

import argparse
import hashlib
import json
from pathlib import Path

import fontTools
from fontTools.fontBuilder import FontBuilder
from fontTools.pens.ttGlyphPen import TTGlyphPen
from fontTools.pens.t2CharStringPen import T2CharStringPen
from fontTools.ttLib.tables._c_m_a_p import CmapSubtable


parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("output", type=Path)
parser.add_argument("--format", choices=["ttf", "otf"], default="ttf")
parser.add_argument("--symbol", action="store_true", help="Use the original private-use symbol character map.")
arguments = parser.parse_args()
output = arguments.output.resolve()
output.mkdir(parents=True, exist_ok=True)
true_type = arguments.format == "ttf"
family = "OdsOox Fixture" if true_type else "OdsOox Fixture CFF"
identifier = "OdsOoxFixture" if true_type else "OdsOoxFixtureCff"
if arguments.symbol:
    family += " Symbol"
    identifier += "Symbol"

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
    font = FontBuilder(1000, isTTF=true_type)
    font.setupGlyphOrder([".notdef", "space", "A"])
    font.setupCharacterMap({32: "space", 65: "A"})
    if arguments.symbol:
        symbols = CmapSubtable.newSubtable(4)
        symbols.platformID, symbols.platEncID, symbols.language = 3, 0, 0
        symbols.cmap = {0xF020: "space", 0xF041: "A"}
        font.font["cmap"].tables = [symbols]
    glyphs = {}
    for name in [".notdef", "space", "A"]:
        pen = TTGlyphPen(None) if true_type else T2CharStringPen(500 if name == "space" else 1000, None)
        if name == "A":
            pen.moveTo(outline[0])
            for point in outline[1:]:
                pen.lineTo(point)
            pen.closePath()
        glyphs[name] = pen.glyph() if true_type else pen.getCharString()
    if true_type:
        font.setupGlyf(glyphs)
    else:
        font.setupCFF(identifier + "-" + style, {"FamilyName": family, "FullName": family + " " + style, "Weight": style}, glyphs, {})
    font.setupHorizontalMetrics({".notdef": (1000, 0), "space": (500, 0), "A": (1000, 100)})
    font.setupHorizontalHeader(ascent=800, descent=-200)
    font.setupNameTable({
        "copyright": "MIT; original analytic OdsOox fixture glyphs.",
        "familyName": family,
        "styleName": style,
        "uniqueFontIdentifier": identifier + "-" + style + "-1",
        "fullName": family + " " + style,
        "psName": identifier + "-" + style,
        "version": "Version 1.000",
    })
    selection = (1 if italic else 0) | (32 if weight == 700 else 0) | (64 if weight == 400 and not italic else 0)
    font.setupOS2(
        sTypoAscender=800, sTypoDescender=-200, usWinAscent=800, usWinDescent=200,
        usWeightClass=weight, fsType=0, fsSelection=selection,
    )
    font.setupPost(italicAngle=-12 if italic else 0)
    if arguments.symbol:
        font.font["OS/2"].ulCodePageRange1 = 0x80000000
        font.font["OS/2"].ulCodePageRange2 = 0
        for index in range(1, 5):
            setattr(font.font["OS/2"], "ulUnicodeRange" + str(index), 0)
        for name in font.font["name"].names:
            if name.platformID == 3:
                name.platEncID = 0
    font.setupMaxp()
    font.font["head"].macStyle = (1 if weight == 700 else 0) | (2 if italic else 0)
    font.font["head"].created = font.font["head"].modified = 2082844800
    font.font.recalcTimestamp = False
    path = output / (identifier + "-" + style + "." + arguments.format)
    font.save(path)
    rows.append({
        "style": style, "weight": weight, "italic": italic, "name": path.name,
        "bytes": path.stat().st_size, "sha256": hashlib.sha256(path.read_bytes()).hexdigest(),
    })

print(json.dumps({"fontTools": fontTools.__version__, "license": "MIT; original analytic glyphs", "fonts": rows}, indent=2))
