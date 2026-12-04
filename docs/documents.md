# Text-document conversion: ODT → DOCX

See the [usage example](../README.md#use-the-library) and
[stream and memory contract](memory.md) for `TextDocumentConverter.ConvertAsync`.

ODT input uses ODF 1.2–1.4 ZIP32 with matching mimetype and manifest identities.
The reader checks XML, paths and CRCs. Encryption and ZIP64 fail. Empty script and event
registries are accepted. Script code, event bindings and unknown registry content require loss
permission and are omitted.

## Document settings

The settings below apply when declared in `settings.xml`. Flags take Boolean
values. `PrinterIndependentLayout` takes a string, `CharacterCompressionType`
takes a short, and revision IDs use signed 32-bit storage with unsigned ordering.
XML whitespace is accepted. Malformed or duplicate settings fail.

### Editing, view and saved state

| Setting | DOCX behavior |
| --- | --- |
| `InBrowseMode` | Web or print view |
| `ShowRedlineChanges` | Revision markup visibility, independent of recording and comments |
| `LoadReadonly` | `true` advises read-only opening. `false` opens for ordinary editing. |
| `ProtectForm` | Enforces form and body-section protection. Unprotected sections stay editable. Disabling enforcement with protected sections requires loss permission. |
| `ProtectBookmarks`, `ProtectFields` | `false` uses native defaults. `true` requires loss permission. |
| `EmbedFonts`, `EmbedSystemFonts` | Retain the save policy and the include/exclude preference for system fonts independently. |
| `EmbedOnlyUsedFonts`, `EmbedLatinScriptFonts`, `EmbedAsianScriptFonts`, `EmbedComplexScriptFonts` | Accept unrestricted embedding (`false`, `true`, `true`, `true`). Other selections require loss permission. Embedded font assets follow the [font profile](#text-styles-and-navigation). |
| `RsidRoot`, `Rsid` | Retain root and saved revision-session IDs. Zero IDs, sessions before the root and Writer-specific run or paragraph markers require loss permission. |
| View area | Four zero signed 64-bit coordinates use the native default. Nonzero or incomplete rectangles require loss permission. |
| `IsLabelDocument` | `false` uses ordinary editing. Synchronized labels require loss permission. |
| `SaveGlobalDocumentLinks` | Inactive in ordinary ODT. Enabled `text:global` requires loss permission. Master-document packages are outside the profile. |
| Database settings | Empty names and commands and command type zero use native defaults. Other values require loss permission. `EmptyDbFieldHidesPara` is inactive without database display fields. Lossy conversion keeps their caches and paragraphs. |

### Typography, paragraphs and tables

| Setting | DOCX behavior | Cases requiring loss permission |
| --- | --- | --- |
| `AddExternalLeading`, `UnxForceZeroExtLeading` | `AddExternalLeading` inverts `noLeading`. | `UnxForceZeroExtLeading=true` with active external leading. |
| `MsWordUlTrailSpace`, `MsWordCompTrailingBlanks` | `MsWordUlTrailSpace` controls trailing-space underlining. `MsWordCompTrailingBlanks=true` uses native alignment and underlining. | `MsWordCompTrailingBlanks=false`. |
| `DoNotJustifyLinesWithManualBreak` | Suppresses justification at manual line breaks. |  |
| `JustifyLinesWithShrinking` | `true` uses mode 15 for justified paragraphs and styles. `false` uses legacy justification. | Conflicting layout modes. Authored alignment survives. |
| `UseVariableWidthNBSP` | Keeps Word's fixed-width nonbreaking spaces. | `true`. |
| `IsKernAsianPunctuation`, `CharacterCompressionType` | Punctuation kerning needs run kerning. Independent compression uses `0` for none, `1` for punctuation and `2` for punctuation and Japanese kana. Pinned Writer ignores both DOCX controls. |  |
| `BalanceSpacesAndIdeographicSpaces` | Balances half-width and full-width spaces. |  |
| `AddParaTableSpacing` | `true` adds adjoining margins. Otherwise Word takes the larger margin. |  |
| `HeaderSpacingBelowLastPara` | Final paragraph of an active header or footer outside tables. False or omission suppresses after-spacing. True keeps the margin plus proportional leading above 100%. Direct overrides follow the paragraph and preserve named style margins. | Unresolved or unrepresentable leading. |
| `AddParaTableSpacingAtStart`, `AddParaSpacingToTableCells`, `AddParaLineSpacingToTableCells` | `true` keeps native spacing at supported page, column and story starts for the first flag and at cell bottoms for the other two. | `false`. |
| `UseFormerLineSpacing`, `PropLineSpacingShrinksFirstLine` | `false` and `true`, respectively, use native proportional spacing. | Opposite values. |
| `IgnoreTabsAndBlanksForLineCalculation` | Inactive with uniform Latin metrics in ordinary text or without affected whitespace. Authored breaks separate checks. | Affected inline objects or opaque content. Whitespace and formatting stay editable. |
| `IgnoreHiddenCharsForLineCalculation` | `true` uses native hidden text on ordinary mixed lines. Both values work when hidden metrics fit the visible line or match a blank line. | Other metrics or fully hidden paragraphs. |
| `TabsRelativeToIndent`, `AlignTabStopPosition` | The first supplies the legacy custom tab origin when absent from the ODF paragraph default. The second uses Word's tab layout in centered or right-aligned paragraphs when `true`. | `AlignTabStopPosition=false`. |
| `IgnoreFirstLineIndentInNumbering` | `true` ignores first-line offsets on numbered lines. Defaults to true when Writer configuration omits both this flag and `ConsiderTextWrapOnObjPos`. |  |
| `ApplyParagraphMarkFormatToNumbering`, `DoNotResetParaAttrsForNumFont` | `true` on the first flag lets paragraph marks format numbering. `false` on the second uses native label formatting. | Mark conflicts with the first flag off, or paragraph-decoration inheritance. |
| `ListLabelAlignmentIgnoresDirection` | `false` mirrors alignment with direction. `true` or omission from recognized older producer configurations keeps physical alignment. | Mixed directions within one level. The editable list uses relative alignment. |
| `MinRowHeightInclBorder` | Automatic rows ignore the flag. `true` uses native fixed or minimum sizing with supported borders. | Affected `false` rows or incompatible adjacent borders. Native sizing keeps heights, padding and borders editable. |
| `AdjustTableLineHeightsToGridHeight` | Snaps table line heights to the document grid. |  |
| `CollapseEmptyCellPara` | `true` uses native collapse for an empty trailing cell paragraph after nested content. | `false`. |
| `TableRowKeep` | `true` uses native row keeps in ordinary body tables. | First-paragraph keeps in the first cell with `false`, nested tables, cell sections or secondary stories. Paragraph keeps survive. |
| `InvertBorderSpacing` | False or omission includes side borders, padding and supported shadows in paragraph indents. True keeps authored indents. Cell borders are independent. |  |
| `DropCapPunctuation` | Inactive without drop caps. | Drop caps. Paragraph text survives. |
| `UseOldPrinterMetrics`, `OutlineLevelYieldsNumbering` | Both Boolean values are accepted. Pinned Writer ignores both flags. |  |

### Printing and refresh

| Setting | DOCX behavior | Cases requiring loss permission |
| --- | --- | --- |
| `GutterAtTop` | Moves declared gutters to the top. Omitted widths stay zero. |  |
| `PrinterIndependentLayout` | `disabled` uses printer metrics. `high-resolution` uses device-independent layout. | `low-resolution` keeps device independence with a virtual-printer resolution warning. |
| Printer defaults | Accepts empty `PrinterName`, `PrinterSetup` and `PrintFaxName`. Accepts enabled `AllowPrintJobCancel`, `PrintTables`, `PrintLeftPages` and `PrintRightPages`, and disabled `PrinterPaperFromSetup`, `PrintPaperFromSetup`, `PrintReversed`, `PrintProspect` and `PrintProspectRTL`. | Other values. |
| `PrintDrawings`, `PrintGraphics` | The later alias wins. `true` uses native print preferences. | `false`. Objects stay editable. |
| `PrintAnnotationMode` | 0–3 are inactive without source comments. | Other short values or source comments. Word's markup preferences apply and supported comments stay editable. |
| `PrintHiddenText` | `false` uses Word's default. Supported hidden content stays editable. | `true` with hidden-text styles or fields. |
| `PrintEmptyPages` | `true` uses native printing. Authored blanks remain printable. | `false` with numbered restarts that can insert blanks or left/right-only layouts. |
| `PrintBlackFonts`, `PrintControls`, `PrintTextPlaceholder` | Defaults are `false`, `true`, `false`, respectively. | Forced black printing, form controls and placeholders. Opposite control or placeholder flags need permission when their content occurs. |
| `ContinuousEndnotes` | `true` uses native continuous flow. | `false` with endnotes. Notes stay editable in native flow. |
| `FieldAutoUpdate` | [Field refresh](#fields-properties-and-indexes) | |
| `ChartAutoUpdate`, `LinkUpdateMode` | Chart refresh is inactive without charts. Accepts link modes 0–3. Pinned Writer imports link policy from its profile. | Writer charts or linked sections. Supported chart previews and section caches survive. |

### Drawing layout

| Setting | DOCX behavior | Cases requiring loss permission |
| --- | --- | --- |
| Floating frames | Legacy modes shift the anchor origin. Mode 15 uses the unshifted origin. | Offset mismatches, negative paragraph-relative offsets for wrapped drawings in mode 15, and vertical-offset conflicts beside wrapped frames or tables. |
| `UseFormerObjectPositioning` | `false` uses modern spacing. Writer configurations default to legacy positioning. | Legacy positioning for floating drawings measured from paragraph tops or middles. |
| `ConsiderTextWrapOnObjPos` | Inline and unbounded wrap-through placement are independent of this flag. In top-level body tables, flow-constrained drawings with paragraph offsets use native placement when the flag is off or the drawing wraps through. | Other combinations outside the cell alignment rule below. |
| `ForceTopAlignmentInCellWithFloatingAnchor` | With wrap influence, mode 14 keeps authored alignment for confined paragraph-relative drawings in aligned body cells with square wrapping or, when `true`, wrap-through. | Outside overlaps, incompatible combinations and conflicts with mode 15. Authored cell alignment remains. |
| `UseFormerTextWrapping`, `SurroundTextWrapSmall` | `SurroundTextWrapSmall` applies only to floating dynamic wrap. `style:wrap-dynamic-threshold` takes a non-negative length where `style:wrap="dynamic"` is declared. | For `UseFormerTextWrapping=true`, floating drawings with text wrap use native wrapping. Floating dynamic wrap uses two-sided square wrapping. See [picture wrapping](#pictures). |
| `MsWordCompMinLineHeightByFly` | Inactive without inline drawings. Element anchors override graphic styles. | Possible inline drawings use native line height. |
| `ClipAsCharacterAnchoredWriterFlyFrames`, `ClippedPictures` | Picture clipping is inactive for supported still images and inline pictures. Supported pictures retain their dimensions. | Enabled inline-frame clipping with possible inline frames keeps authored widths. Possible floating animations or placeholders. |
| `DoNotCaptureDrawObjsOnPage` | Inactive for inline and page anchors. Omission uses page capture with `ConsiderTextWrapOnObjPos` declared or in LibreOffice files without configuration. Other Writer configurations default to unbounded placement. | Capture after edits, unconstrained character-relative origins, flow-constrained page positions and unbounded mode 15 cell anchors. |
| `DisableOffPagePositioning` | `true` preserves free wrap-through body offsets even with page capture. Other wraps follow their capture policy. | Unqualified story anchors, flow constraints, unconstrained character origins and unbounded mode 15 cell anchors. |
| `BackgroundParaOverDrawings` | `true` matches Word's paragraph and cell shading over behind-text drawings. | False or omitted when both occur. Table or row fills supplied to cells over these drawings. |
| `SubtractFlysAnchoredAtFlys`, `PaintHellOverHeaderFooter` | Lossy conversion keeps editable content and Word paint order. | Declared frame clipping with floating frames or frames outside ordinary inline body content. Behind-text body drawings with populated active headers or footers regardless of the paint setting. |
| `MathBaselineAlignment` | Inactive without formula objects. | Linked and inline [equations](#equations) use Word alignment. |

See [editor save settings](properties.md#editor-save-settings) for format attribution and versions.

## Text, styles and navigation

### Inline text and annotations

Paragraph order, authored empties, Unicode and nested spans survive. XML whitespace
collapses. Explicit spaces, tabs and breaks remain significant.
`loext:marker-style-name` formats the native paragraph mark independently of body
text. Explicit list-level formatting wins. Numbered marker positions, unmatched
bullet weight or posture, and strikethrough on an automatic list tab need loss
permission and keep supported text and formatting.

| Feature | Editable mapping | Cases requiring loss permission |
| --- | --- | --- |
| Ruby | Formatted, aligned guide above the base. | Below-base guides move above. A single Han character with a Bopomofo guide can retain an editable right-side guide with diagnosed spacing differences. Edge or interior tabs with base characters keep the guide and tabs with changed positioning. Tabbed bases without characters or unsupported bases (including links, fields, line breaks or nested ruby) keep ordinary base content and lose the guide. |
| Two-line text | Groups adjacent formatted runs with no brackets or matched `()`, `[]`, `<>` or `{}`. Word mode 14+. An unbound East Asian face uses the Latin face. | Other brackets are omitted. Word displays unbroken Latin words and digits on one reduced line. |
| Kumimoji | Combines up to five leading Han, kana, Bopomofo or fullwidth Latin letters and digits at one size. Later text stays ordinary. | Unmapped glyphs, incompatible tracking or positioning, or markup in the prefix keep ordinary text. |

- **Visibility.** `text:display` keeps editable hidden (`none`), visible
  (`true`), `condition` with `text:condition="none"`, and inherited resets.
  Fields and sections use separate controls.
- **Case.** `fo:font-variant` keeps normal and small caps. `fo:text-transform`
  keeps uppercase and resets for ordinary Latin, Greek, Cyrillic, Armenian
  and fullwidth letters, including Turkish dotted I. Sharp S, Georgian,
  ligatures and accented Greek in Greek-language runs are outside the profile.
  Lowercase, capitalization and active transforms with small caps require
  loss permission and keep small caps. `SmallCapsPercentage66=false` keeps
  Word's 80% display. The 66% policy requires loss permission.
- **Emphasis.** `style:text-emphasize` uses ODF script ranges for Asian-only
  filled circles above or below, hollow circles and accents above, and `none`
  resets. Calligraphic dots, hollow circles or accents below, and active
  mixed-script label emphasis require loss permission. Pinned Writer drops
  added filled-circle marks on DOCX save.
- **Background.** Text and paragraph RGB fills and transparent resets inherit
  separately from cell shading, including in headers, notes and labels. Images
  and `draw:fill` require loss permission and keep any solid color. Pinned
  Writer can ignore an automatic paragraph's transparent reset over a colored
  parent.
- **Opacity.** `loext:opacity` and legacy `draw:opacity` use Word 2010 text fills
  and mode 14 for 0–100% in 0.001% steps. At 0%, automatic color stays opaque
  and explicit RGB stays stored and invisible. Opacity-only styles bind color
  at use sites. Labels need a bound foreground. Editors can ignore opacity,
  freeze automatic fills on export or reset opacity on color edits.
- **Relief, outline and shadow.** Embossing, engraving, outline and resets
  stay editable. `fo:text-shadow` keeps one shadow with signed physical
  offsets, optional blur, and sRGB or resolved foreground. `none` resets it.
  Outlines can coexist with shadows and carry stroke opacity. Conflicts
  require loss permission. Opacity displaces relief and keeps any outline.
  Without opacity, relief overrides outline and shadow. Lossy conversion
  keeps the first stacked shadow, supplied sRGB for ICC, and black for
  automatic foreground. Relative or device-dependent offsets and system
  colors require omission. Pinned Writer uses a preset shadow.

### Styles and fonts

Named parents resolve within their family. Automatic styles and aliases resolve in
their declaring part, with font alias fallback from content.xml to styles.xml.
Missing references, duplicates and inheritance cycles fail.

Named paragraph next styles allow forward references and cycles, including self-links.
An omitted link continues the same style. Automatic paragraphs use their common parent's
link. Explicit automatic or nonparagraph links require loss permission. Named paragraph
styles keep parent links and inherited vertical margins unless an explicit reset or local
automatic margin applies. Most other properties use resolved values.

Word style names need 1–253 UTF-16 units, with no surrounding whitespace, tabs, carriage
returns or ASCII commas. Invalid names and exact duplicate named paragraph labels require
loss permission. The matching source key or first declaration keeps a duplicated label.
Generated names obey the same limits and keep bindings. Table captions keep authored names.
Writer's canonical `Heading`, `List`, `Caption` and `Index` classes use native style
identities. Qualified `Text body` based on `Standard` maps to Word's `Body Text` for
paragraphs, next-style links and named TOC selections. Conflicting names, contextual spacing,
automatic child styles or ambiguous declaration order require loss permission for this
class. Writer’s empty canonical `Standard` maps to Word’s built-in `Normal` when the
document has no competing style name or TOC and the default geometry qualifies.
The paragraph default may declare zero before and after margins with 100% line spacing.
Directly bound ordinary body paragraphs inherit that line spacing from the native style.
Local line spacing, other default geometry and named classes follow their existing rules.

Faces and direct script-specific names carry roman, swiss, modern, script, decorative and
fixed/variable pitch hints. Direct hints need a name on the same property element.
Matching names merge complementary hints. Conflicts keep the first native hint or
alias with loss permission. System-family selection requires loss permission. An exact simple
Writer content duplicate with no content-style font bindings adds no second warning.
A usable embedded font can supply a blank or omitted family. Otherwise a missing family needs loss
permission and falls back to direct or inherited selection.

Embedded static TrueType and CFF OpenType keep bytes, aliases, permissions, subsets and
regular/bold/italic/bold-italic bindings. The font supplies missing family names, linking
flags and character maps. Explicit descriptors must agree. Container bounds and checksums
are validated without decoding glyphs. Unused assets stay unbound. Identical alternatives
share a binding. Competing files survive with a selection warning. Variable/CFF2 fonts,
collections, web-font containers, unsupported descriptors and fonts lacking a Unicode family
or Unicode/symbol map require omission. Editors can rewrite fonts on save.

### Character and paragraph formatting

| Formatting | Supported subset |
| --- | --- |
| Runs | Latin/East Asian/complex font families or aliases, 1–1638 pt sizes, bold/italic and resets, RGB/automatic color, underline, single and double strikethrough |
| Run placement | Superscript/subscript, percentage offsets, relative heights and baseline resets |
| Paragraphs | Horizontal LTR/RTL direction, alignment, spacing, indents, mixed-script autospace, keep controls and paired widow/orphan limits |
| Tabs | Left/center/right stops, explicit dot alignment with Latin `en-US`, native leaders and global default interval |
| Lengths | pt, in, cm, mm, pc, rounded to half-points/twips |

Each effective Word run-font name, including in an equation, is limited to 31 UTF-16 code units.

Underlines use RGB or font color. Automatic or bold single lines use solid, dot, dash,
long dash, dot-dash, dot-dot-dash or wave. Double lines use solid or wave. Single solid
can skip interword spaces. Other whitespace, weight and double-line combinations require
loss permission. Numeric and other named widths fall back to automatic. Fixed colors
bind at use sites. Named styles keep pattern and weight for font-color resets.

Single and double solid strikethrough use automatic weight, continuous spacing and font
color. When double lines occur, resolved effects bind to runs and labels for inherited
switches and resets. Other patterns, colors, widths, word-only lining and glyph substitutions
require loss permission and keep text and solid line count.

Paragraph styles keep editable RGB solid, dotted, dashed and double borders with side
overrides and resets. Word rounds strokes to eighth-points and distances to points.
Insets above 31 pt, independent adjacent edges, differently resolved partial boxes and
unbound vertical padding require loss permission.

Paragraph, table-cell and page double borders use explicit inner stroke, gap and outer
stroke widths in place of the generic width. Equal and matching thin/thick presets stay
editable. Loss permission covers unmatched components, which use equal components of
similar total width, and pixel components, which use the generic width. Components are
inactive on other strokes. Physical components also set the paragraph inset.

Black, unblurred lower-right shadows stay editable when both offsets match all four
single-line border widths. Other shadows are omitted with loss permission. Widths outside
Word's editing choices keep their authored size in the package with loss permission.

### Text flow

#### Indents and numbering

With `AutoFirstLineIndentDisregardLineSpace=true` or no Writer configuration,
`style:auto-text-indent` sets editable one-character first-line indents for Japanese and Korean,
and two-character indents for other supported languages. Resets restore inherited or explicit
lengths. A present configuration with the flag off or omitted uses line spacing. That mode,
independently styled runs, opaque leading content, numbered starts and drawing labels need loss
permission.

Left decimal line numbers support intervals of 1–100 (default 5), positive offsets up to
22 inches, continuous or per-page restarts and a named character style. Word treats zero offset
as automatic. Explicit offsets rounded to zero use one twip (0.05 pt) with loss permission.
With numbering enabled and offset omitted, Writer hides labels. Conversion leaves numbering
off with loss permission.

Paragraph inclusion inherits and resets via `text:number-lines`. Local restarts (`text:line-number`)
need loss permission when that group explicitly enables numbering, as do explicitly disabled
configurations, other margins or formats, skipping empty lines, counting text boxes, separators
and native role collisions. Word drops dormant settings on save and uses its defaults on re-enable.
Editors may paginate and count empty paragraphs differently at section changes.

#### Hyphenation

Automatic hyphenation inherits by paragraph and story. Resets, unselected paragraphs, unused styles
and generated paragraphs are inactive. Enabled paragraphs must agree on document-wide policies.
Lossy conversion drops conflicts.

| Property | Supported values |
| --- | --- |
| `fo:hyphenation-ladder-count` | `no-limit` (default) or 1–65,535 consecutive lines. |
| `loext:hyphenation-no-caps` | Allow (default) or prevent hyphenation of all-capital words. |
| `loext:hyphenation-zone` | `no-limit` and omission map to native zero. Word substitutes 360 twips for zero and drops it on reexport. Positive zones of 1–31,680 twips require Word mode 12 or 14. |

Loss permission covers character, table and list-label policies, unmapped limits, and either
`HyphenateURLs` value with automatic hyphenation. The URL case retains links, text and native
hyphenation. Writer's default paragraph limits are accepted while paragraphs and labels have
inactive hyphenation. Breaks depend on editor dictionaries.

`fo:hyphenation-keep` supports `auto` and single-column `page`. Columns use
`loext:hyphenation-keep-type="column"`. Keeping moves the word, or the whole line with
`loext:hyphenation-keep-line="false"`. Active policies must agree and use Word mode 15. With loss
permission, keeping overrides positive zones, disabled external leading and enabled page-start
spacing. Page-only keeping outside single-column pages needs loss permission. Writer handles it
as column keeping and moves the line by default.

#### Tabs

Custom sets replace inherited stops, even when empty. Stops default to the leading indent.
Eligible unindented LTR body paragraphs keep left, center and right stops
with no leaders or native dot leaders editable through a named owner, an immediate
named child, or a continuous chain of plain named descendants. An explicit
outer-margin origin also supports editable hyphen, underscore and middle-dot
leaders. With that origin, a positive leading indent can stay inherited when
the non-root tab owner sets it or inherits it from its immediate non-root named
parent. Right and first-line indents stay editable when one style declares the
complete group, or the owner overrides one with a positive value and its parent
declares all three positive values. This profile includes decimal stops with an
authored dot and explicit en-US on the named style path. Hanging indents and other
partial overrides retain direct formatting. A descendant's replacement set, including an empty set, keeps the
owner's tab formatting direct. Other style and story profiles retain their
direct formatting.

Word permits 64 records per set including clears, within ±22 inches after resolution. Paragraph
defaults can select the outer margin with `text:relative-tab-stop-position` and set the global
interval with `style:tab-stop-distance`. The ODF 1.4 position setting overrides a conflicting
legacy flag with a warning. Ordinary styles ignore both attributes. The default graphic style's
`loext:tab-stop-distance="0"` uses the global interval for drawing labels. Cell-default intervals,
other placements and positive extension values need loss permission.

`TabOverflow` covers custom stops. `TabOverMargin` and `TabOverSpacing` also cover automatic stops.
Applicable settings need loss permission even if a later edit first activates the custom stop.
Zero intervals and shifted indent-relative grids also need loss permission when used by tabs.
Lossy conversion keeps tabs, stops and the stored interval.

Character alignment supports `.` with explicit `en-US`. Word uses the host separator for tabs and
`decimalSymbol` for fields. Dot, hyphen, underscore and middle-dot leaders override line style.
Solid, dotted and dashed single lines map to native leaders. Loss permission covers other
delimiters, patterns, double lines, colors and widths.
[Host separator](https://support.microsoft.com/en-gb/word/use-decimal-tabs-to-line-up-numbers-with-decimal-points) ·
[DOCX `decimalSymbol`](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.decimalsymbol)

#### Language and text metrics

`text-autospace` (`none`/`ideograph-alpha`), `style:line-break` (`normal`/`strict`) and
`style:punctuation-wrap` (`simple`/`hanging`) inherit and reset independently. Punctuation depends
on language. On DOCX import, pinned Writer ignores off flags for autospace and strict line breaking
and reverses the hanging-punctuation flag.

Font and language slots inherit separately for Latin, East Asian and complex scripts. Full RFC
tags take precedence. Numbering needs complete locales. Country or script without language needs
loss permission. With neither script nor full tag, paired `none` language and country on Writer's
default graphic style inherit the language of the containing text.

A centered Writer named paragraph style with no local final-line alignment can declare
single-word expansion off. An enabled expansion or another alignment combination requires
loss permission when the source declares the property.

Complex runs use Word's separate size (initially 12 pt), weight and slant. East Asian metrics
use separate runs and styles. Unmapped scalars follow the preceding script, initially Latin.
Loss permission covers explicit script overrides. Mixed-script labels and note marks with
incompatible metrics fall back to Latin with loss permission.
[ODF script classification](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-style_script-type)

Named paragraph, character and cell styles resolve relative sizes and offsets against the
script-specific parent or family default (12 pt fallback). Native styles store half-points.
Weights 400/700 map to normal/bold. Invalid weights fail. Loss permission covers other numeric
weights, oblique, fallback lists (keep first family), relative values in automatic or default
styles, list-level relative sizes, and relative size with nonzero offset (keep size).

Kerning and letter spacing inherit separately. Normal spacing resets to zero. Physical spacing
rounds to twips within ±22 inches. Pixels need loss permission. Pinned Writer enables kerning at
any nonzero native threshold.

`style:text-position` inherits offset and height together. Bare `super`/`sub` selects automatic
alignment and size. Numeric offsets use unscaled script height. Omitted height defaults to 58%
off baseline and 100% on baseline. Explicit height with automatic alignment gives a 33% rise or
8% drop. Offsets and sizes round once to half-points. Values outside ±22 inches or 1–1638 pt fail.
Relative placement needs a bound definition and compatible bound numbering labels. Defaults are
Liberation Serif 12 pt, black, ordinary text and zero paragraph spacing.

`style:use-window-font-color` selects automatic color. Local RGB overrides inherited automatic
color. A local selector wins over local RGB. Explicit false restores the bound RGB or default black.

#### Direction and paragraph spacing

Horizontal LTR/RTL inherit and reset (`page` selects LTR). Logical alignment follows direction
and physical alignment keeps its edge. Vertical or sideways writing, automatic direction and
RTL layout objects need loss permission.

Ordinary body paragraphs follow a named owner and its immediate named child with a master-style
group and no paragraph default for the property.

| Property | Additional requirements |
| --- | --- |
| Centered or physical-right alignment | Unindented LTR paragraphs and a plain child. An explicit LTR owner can have positive side margins and a first line at or to the right of the body’s left edge. Alignment and indents follow a continuous chain of plain named styles. For a centered owner, direction also follows the chain. For a physical-right owner, direction stays explicit. |
| Physical-left reset | Unindented LTR paragraphs, a plain child and a qualified physical-right named ancestor. Any intervening named styles must be plain. |
| Logical start or end alignment | Unindented paragraphs inherit alignment and direction from an explicit LTR or RTL owner through plain named styles. A terminal automatic style that sets both vertical margins and disables contextual spacing can keep its own explicit direction while inheriting alignment. |
| `fo:keep-with-next` | Active on the owner |
| `fo:keep-together` | Active on the owner, with fixed line height, inactive Keep With Next and disabled widow control |

Authored ancestor settings and descendant overrides keep values direct. Word can remove
equal alignment or Keep With Next overrides on save.

Top, middle and baseline character alignment inherit through named styles. Automatic styles keep
local overrides. Bottom and explicit automatic alignment keep inherited alignment with loss
permission.

Eligible body paragraphs follow named horizontal and first-line indents. Top-margin-only
automatic children inherit in ordinary body paragraphs and eligible cells. A master-style group
keeps simple named descendants live and lets automatic children with both vertical margins
follow an indirect named chain. Local overrides keep their owner, including zero and parent-equal
indents.

Live cell indents need a top-level body table whose fixed width matches its columns. One column
supports left or center. Multiple positive absolute-width columns support center, or left or right
when the table fits single-column body flow. Left allows a nonnegative inset and right requires
zero. Cell paragraph or text fallback, repeated rows or cells, header rows, merges, explicit row
heights and vertically centered or bottom-aligned cells keep indents direct.

Widow and orphan counts inherit separately. Two lines at both ends enable widow control.
Zero or one at both ends disables it. Other pairs keep inherited control with loss permission.
Contextual spacing suppresses adjoining margins when both paragraphs enable it and share a
named style or parent. Local margins, explicit resets, and automatic run and paragraph-mark
formatting take precedence. Conditional styles are unsupported.

Normal, proportional, fixed and minimum heights inherit. Local `fo:line-height` overrides minima
and extra leading. Explicit overrides stay direct. Word can drop parent-equal heights on save.

| Context | Editable line-height inheritance |
| --- | --- |
| Eligible body paragraphs | Named styles and top-margin-only automatic children keep fixed height, authored 50–100% and above-single spacing live. |
| Automatic children in body paragraphs | Both vertical margins alone keep fixed height. Setting `style:contextual-spacing="false"` as well keeps above-single spacing. |
| Plain named descendants with a master-style group | Fixed height in ordinary body paragraphs and on later style application, including paired vertical margins with contextual spacing off. |
| Ordinary single-section body paragraphs without a line grid | Direct named styles keep minimum height live. With a master-style group, a plain child follows one or two named links, including an editable plain intermediate. Named children also qualify in ordinary paragraphs of active auto-height default headers and footers without a separate body gap. |
| Fixed-size run-through frames with explicit paragraph-relative offsets | Named fixed height, including automatic children that specify only both vertical margins and contextual spacing off. |
| Fixed bottom-to-baseline inline frames | The same automatic children qualify in ordinary paragraphs with normal line spacing, zero outer margins and offsets. Top-to-baseline uses an unraised Word run with four explicitly zero outer margins. |

Proportions round to 1/240 of a line and lengths to twips. Nonpositive or unrepresentable
heights fail with `FormatLimit`. Standalone zero `style:line-spacing` resets to normal. Other
extra leading, nonzero pixels, font-independent spacing and concurrent minimum and extra leading
need loss permission. Writer can clamp percentages below 50%.

Word uses paragraph-mark metrics for blank paragraphs and final empty lines. Font-dependent
differences from Writer's paragraph defaults or break formatting, including differently styled
whitespace, need loss permission. Breaks, whitespace, formatting and hidden marks stay editable.
Joins across source sections or differing paragraph properties need loss permission.

### Links and bookmarks

Links preserve labels, formatting, whitespace, tooltips, target frames and
supported on-request/new/replace behavior. Repeated destinations share
relationships. Relative links escaping the source package are rebased to the
target package. Conversion opens no targets.

Point and range bookmarks support forward links and overlapping or
cross-paragraph ranges within one story. Safe ASCII names through 40 characters
stay intact. Other names and collisions get deterministic names with internal
links updated. External deep links need the converted name. Self-links target
the document start. Duplicate or unbalanced identities fail.

Unmapped package/object/heading fragments, XML-ID/RDF semantics, named anchors,
automatic activation, and visited styles require loss permission and keep the
label. Tooltips over 260 characters and frame names over 255 are omitted with
warnings.

## Lists, headings and tables

### Lists

Numbering supports nine levels, headers, multiple paragraphs per item, starts,
restarts and continuation across gaps. The first direct paragraph advances the
counter. Sublists-only items keep implicit ancestor counters. Explicit continuation
references override the flag. Named and automatic scopes, inherited levels and
declaring-part font aliases survive. Extra definitions require loss permission.
Active levels beyond nine or out-of-range counters fail.

Numbering names above Word's 253 UTF-16 code unit limit require loss permission
and shorten at a character boundary. Bindings, counters and commas survive.

Labels support decimals, repeated Latin letters (a…z, aa, bb…), Roman numerals,
suppression and Unicode bullets. Modern alignment keeps indents, margins, tabs,
separators and fonts. Legacy width-and-position lists keep alignment and minimum
distance. Mixed-direction levels with physical alignment and first-line offsets
with reserved label space require loss permission.

Empty labels omit separators and tabs unless `NoNumberingShowFollowBy` is enabled.
Visible labels keep separators. `TabAtLeftIndentForParagraphsInList=true` enables
both the hanging indent and list stop. Loss permission covers later stops when
Word mode 15 uses an indent the source skips, and body tabs between an ordinary
stop inside the hanging indent and a later list stop with the indent stop disabled.
Authored tabs stay editable.

Named `number:num-list-format` templates keep literals and reordered or repeated
level placeholders. `style:num-list-format-name` overrides legacy affixes and
display level. Declaring-part names take precedence over common styles.
Suppressed counters and references above the current level contribute no number.
Literal-only labels survive. Numeric bullet placeholders and literal percent-digit
sequences require loss permission.

`loext:num-list-format` overrides legacy affixes and uses `%1%`–`%9%` markers.
Suppression keeps inferred outer affixes for the current counter and removes
literals through the next percent sign for an ancestor. Unavailable levels stay
literal with a warning. Trailing suppressed references, named-template conflicts
and inline bullet formats require loss permission. Conflicts keep the named
format or bullet. Word can drop repeated current-level placeholders after
renumbering and saving.

Bound text can substitute for unavailable ancestors while the current counter
stays live. Loss permission covers patterns above 31 UTF-16 positions, counting
each numeric placeholder once, or patterns with more than nine placeholders or
a line feed. DOCX keeps the complete pattern. Word can truncate it, show excess
placeholders literally or drop line feeds.

Word keeps numeric labels together. `UnbreakableNumberings=false` requires loss
permission for breakable bound labels. Numbering stays editable. With the setting
absent, Writer can still wrap source labels.

Affixed and supplementary-plane bullets use constant templates. With loss permission,
embedded PNG and JPEG bullets with explicit dimensions remain editable list labels.
Editors can resize or reposition the graphics. Other image labels,
synchronized letters (aa, ab, …), cross-level consecutive counters, item
overrides, numbered paragraphs, non-100% relative bullets and percent affixes
require loss permission. Item text remains intact.

### Headings

Headings keep outline levels 1–9. The outline style controls labels and layout.
Heading style overrides share its counters. With `UseOldNumbering=true` or a
Writer configuration without the flag, a missing ancestor displays its start
minus one and its first heading uses the start. Otherwise missing ancestors
consume their initial values. Higher headings reset lower counters. Suppressed
counters stay put. Enabled restarts use the specified start or zero. Inactive
starts have no effect. Ordinary lists keep their own counters for nested headings.

Paragraph defaults keep outline metadata. Existing ordinary paragraphs suppress
inherited levels. Extra definitions require loss permission. Active levels above
nine fail. Heading IDs, conditional styles and broader heading references remain
outside the profile.

### Tables

Tables support up to 63 columns, rectangular merges, unmerged repeats, nesting, paragraphs
and lists. Out-of-grid or overlapping merges, missing covered cells and vertical merges in
repeated rows fail. Missing trailing ordinary cells become empty. Repeated XML identities
bind to the first copy and warn.

Cell formatting resolves explicit parents and row, column and family defaults, including
resets. Paragraph and span formatting overrides cell text properties. Table names become captions.
Table styles keep their identities. Row, column and cell styles store resolved properties.

Native layout keeps physical widths, alignment, indents, row height and splitting, contiguous
initial headers, fills, padding, basic borders and vertical alignment. Fixed-width tables support
weighted columns. The nearest fixed or minimum height applies independently. Optimal rows grow
from inherited minima. Fixed heights round to at least one twip. The row-height limit is 31,680 twips.

With loss permission, left-aligned fixed body tables keep direct `tb-rl` editable as `tbRlV`.
The table needs an absolute multi-column grid and collapsed borders. Only unmerged, unrepeated
top-aligned cells in fixed-height body rows qualify. Native line and row geometry can differ.
Inherited or ineligible `tb-rl` is omitted. Writer can resave `tbRlV` as `tbRl`, changing glyph
orientation on Word reopen.

Collapsed borders choose the wider exact-decimal edge before rounding. Side declarations
override shorthand, and physical stroke order is independent of edge ownership. Cells use
the [shared double-border rules](#character-and-paragraph-formatting). Without explicit
components, the generic width divides equally into two strokes and a gap (0.25–12 pt each).
Excess comparison precision fails.

Shared edges have one owner. Word can draw competing partial borders separately. Where merges
prevent assignment, lossy conversion keeps source borders on unresolved segments and resolves
independent edges. Separating borders, table formulas and types, covered-cell content and styles,
noncontiguous headers and weights without a total width require loss permission.

## Pictures, pages and stories

### Pictures

Manifest PNG, JPEG and SVG bytes survive, including unreferenced images. Package
IRIs allow escapes and ordinary dot segments. Missing members and malformed
containers fail. Validation checks containers and SVG XML without decoding pixels
or resolving resources. The first supported alternative wins. SVG uses Office
2019+ binding with the first later PNG/JPEG fallback, if present.

Pictures keep inline, paragraph, character and page anchors, fixed sizes,
supported reference areas, alignment, offsets, stacking, mirrors, metadata and
whole-image links. Wrapping supports square, top-bottom and run-through. Explicit
unlimited paragraph wrapping uses native wrapping. Finite paragraph limits require
loss permission. Repeats get distinct IDs. Standalone frames before first-page body
blocks use the first paragraph or a one-twip carrier. Later standalone frames need
explicit page sequences.

Nonpositive 32-bit `ImagePreferredDPI` uses the default. Positive values require
loss permission. Word uses its default insertion size and keeps existing pictures intact.

| Picture effect | Native mapping and limits | Cases requiring loss permission |
| --- | --- | --- |
| Baseline shift | Combines with text shift within ±22 inches. | |
| Opacity | Inherits and resets, multiplying pixel alpha by 0–100% at 0.001% precision. | |
| Raster color | Standard mode, 100% gamma, zero brightness, contrast and channel adjustments, inversion off. | Active adjustments, including the watermark approximation below. |
| Crop | PNG/JPEG with density and no EXIF keep signed physical insets rounded to 0.001% of image size. `auto` resets. Crops with no visible area fail. | SVG, missing density or EXIF lose the crop. |
| Transform | Ordered translation and rotation for fixed-size, run-through pictures with page-relative offsets. | Other anchors, group members, scale and shear. |
| Shadow | Inherited `draw:shadow` visibility, RGB, opacity and signed offsets. Visible shadows need color and both offsets. Inline flow reserves extents when picture and shadow opacity are nonzero. | Blur and `style:shadow`. |
| Wrap contour | Fixed-size floating rasters keep one implicitly closed polygon or straight-edged path within the original bitmap. Outside and full wrapping keep the authored side. Coordinates use original pixels or physical units with encoded density. | Crop, mirrors, contour recreation, curves, multiple rings or unsupported placement lose the contour. |
| Contour paint | The outline clips image paint unless `NoClippingWithWrapPolygon=true`. Word stores paint and wrap geometry separately. | |

With loss permission, fixed-size ungrouped body pictures with paragraph anchors
can approximate directly styled watermarks through editable brightness and contrast.
The automatic style needs no parent or conflicting effects. Opaque 8-bit RGB PNG
bytes survive. The profile requires full opacity and excludes ancillary chunks,
interlace, crop and transform.

External, base64 and other media, picture text, frame objects, conditional mirrors
and dynamic wrap require loss permission. With permission, missing dimensions use
intrinsic raster size and aspect ratio from PNG/JFIF density or 96 dpi. SVG-only
frames missing either dimension are omitted. EXIF orientation and color management
are outside the profile.

### Shapes and text frames

Word 2010 and later can edit rectangles with square or circular rounded corners, full
circles and ellipses, straight lines, and enhanced rectangles with full rectangular
paths and text areas and standard connection sites. Enhanced rectangles include
Writer's literal view-box form and imported width and height guides. Shapes use
the [anchors and wrapping for pictures](#pictures). Nested groups keep member
order, geometry, names, alternative text and embedded pictures. The horizontal
`lr-tb` graphic default uses native text orientation. Other graphic writing
modes and drawing-specific overrides require loss permission. Labels retain
paragraphs, supported styles, spans, links, spaces, tabs and line breaks. Shapes
keep solid fills and strokes, opacity, line width, and supported shadows and text
insets. Empty or collapsed groups, independent child anchors, group style effects,
transforms and other contours require loss permission.

Grouped connectors keep saved straight routes, orthogonal routes of up to five
segments, and one to four open cubic segments matching a DrawingML preset within
0.02 mm per control-point axis. Endpoints attach to ordinary sibling rectangles'
side midpoints. Explicit sides allow two twips per axis of Writer rounding. Inferred
sides need a unique match within 0.01 mm per axis. Word reroutes after edits.
Writer DOCX imports can lose live attachments.

Lossy conversion keeps the saved route and qualified sites when routing distances
or endpoints lack a mapping. Standalone connectors become editable straight lines.
Qualified single open paths, including cubic paths outside the presets, become
freeforms. Both detached fallbacks lose routing and attachments. Inline Writer
paths missing start coordinates use the saved baseline when end displacement agrees.
Two standard rectangle sites in one paragraph can establish a common translation
for free-floating paths with fixed paragraph offsets. On single-column pages with
fixed margins, square-wrapped paths can overhang the native wrap box horizontally.
Unsupported routes are omitted with a warning.

Text frames keep fixed widths, fixed or content-sized heights, inline or floating
placement, solid backgrounds, uniform borders and padding. Fixed frames can join
groups. Frame stories retain supported paragraphs, lists, tables, links and inline
pictures. With loss permission, pictures attached directly to a fixed run-through
frame keep offsets from the frame, its content area or horizontal margins when
insets are known. When a uniform visible border replaces a simultaneous drawing
stroke, its width still contributes to the offsets. Pictures on the frame's side
of body text share an editable group with native resizing and stacking. With
explicit paragraph-anchor offsets, separate layers use independent anchors and
stay in place when the frame moves.
Other floating pictures require loss permission and become inline, in a separate
paragraph when standalone.

In the single-column body, Word sizes unbounded, nonwrapping frames to their text
using available width and font metrics. Lossy sizing keeps frames editable and
preserves content. Fixed-width frames wrap nonwrapping text to keep the width.
Other diagnosed cases include variable width bounds, tables or manual line breaks
in automatic-width frames, and `FrameAutowidthWithMorePara`. With that rule, frames
already containing multiple paragraphs use the container width. Equal positive
bounds can set a fixed width or height. Auto-height starts with a positive extent
for text and padding. With loss permission it omits caps and uses positive minima
as initial heights.

Named fixed-size floating frames form editable chains within the body or a single
header or footer. Continuations may have an empty placeholder paragraph. With loss
permission, unmapped chains keep separate stories and repeated linked frames bind
only the first expanded copy. Nested text boxes require loss permission.

### Equations

Inline MathML and frames linking to manifest-declared formula directories use editable Word math.
StarMath must match supported MathML, including explicit `func` spelling, brace direction
and both operand scopes. With loss permission, unverified StarMath and unsupported MathML keep any
supported preview and omit editable math.

- **Tokens and grouping.** Identifiers, numbers, fixed operators, text, rows and square or indexed
  roots. StarMath also supports escaped quotes in quoted text, decimal and scientific numbers,
  infinity, Greek names, unary signs and Latin trigonometric, exponential and logarithmic keywords.
  Juxtaposition keeps groups, including functions with differentials.
- **Fonts and variants.** MathML tokens and `mstyle` support normal, italic, bold and bold italic.
  Sans-serif and monospace use native alphabets where available or editable text runs. StarMath
  `bold`, `nbold`, `italic` and `nitalic` scope weight and slant independently. `font serif`,
  `font sans` and `font fixed` apply to identifiers, numbers, function names and quoted text.
  Greek symbols and operators retain native styling. Formula settings supply fonts.
  Liberation Serif, Liberation Sans and Liberation Mono map to Times New Roman, Arial and
  Courier New.
  Other retained fonts depend on availability.
- **Color and size.** Both formats color tokens, fraction rules, radicals and delimiter marks. StarMath RGBA keeps transparency. Separately colored delimiter marks use literal
  operators with loss permission. MathML point and percentage sizes and StarMath `size` use
  half-points. Fractions and scripts keep explicit operand sizes. Relative StarMath sizes use
  declared base and script sizes or Writer defaults.
- **Scripts and fences.** One script pair per side and ordinary centered scripts allow mixed placement and missing slots. Right-side `rsub`/`rsup` and
  `sub`/`sup` accept either order.
  `mfenced` and expanded operator rows keep paired or one-sided fences and uniform separators including `mline`. Mixed separators use diagnosed literal tokens.
  Fixed and growing edges, including nested pairs, keep independent sizes.
- **Fractions and hidden math.** Fractions keep bars, zero thickness or bevels. Custom thickness or argument alignment requires
  loss permission. `over`, `frac` and `wideslash` keep grouping.
  `binom` stacks two rows. `/` and `slash` use linear fractions. Multiplication, division and
  fixed reverse slashes retain glyphs and grouping. `widebslash` keeps both operands and a
  fixed reverse slash with loss permission. MathML `mphantom` and StarMath `phantom` reserve space for
  editable hidden expressions.
- **Matrices and arrays.** MathML pads short rows with empty cells. Consistent table, row and
  cell alignment sets columns. Conflicts use the table default with a warning. StarMath
  stacks and centered `newline` lines use arrays. Uniform left or right alignment uses a one-column
  matrix. Blank lines stay editable. Stack alignment overrides, spanning cells and labeled rows need
  loss permission.
- **Accents and braces.** Fixed hats, dots and tildes, stretched vector arrows and spanning
  overlines and underlines stay editable. Stretched hats and fixed-width vectors need loss
  permission. Word limits hat width and stretches vectors. Stretching overbraces and underbraces use native grouping
  characters with editable upper or lower annotation limits.
- **Large operators and limits.** Grouped sums, products and integrals keep operands and bounds.
  Native n-ary operators carry side bounds. Limits above or below inline operators carry vertical
  bounds. Mixed positions survive. `lim`, `liminf` and `limsup` keep lower bounds and
  grouped operands. StarMath `from` and `to` stay vertical.

Fixed dimensions, custom offsets, floating placement, other stretching and unmapped formula
formatting require loss permission. Other object settings and display behavior are diagnosed.

### Pages and sections

#### Page starts and grids

Pages keep dimensions, margins, orientation, vertical alignment and supported number formats.
The explicit default layout supplies defaults. Initial layout and stories use the first-block
master or Writer's last `Standard`. Nonempty `style:display-name` overrides `style:name`.
Paragraph and table masters start pages, including repeats. Cell assignments are inactive.
Restarts need page starts. Inherited `auto` clears breaks and restarts. Paired
`fo:break-before="auto"` and `fo:break-after="auto"` on one paragraph property element clear
both inherited breaks. Other same-element break pairs fail. Ordinary page breaks keep the section.
Geometry changes, master assignments, numbering resets and table boundaries retain section
controls. Later master-bound restarts use odd/even sections, parity pages, shared stories and
authored margins.

A named Page Before break can stay editable on its owner and plain immediate child in
single-column body flow without a line grid. An explicit `auto` on an immediate named child
keeps the break off. Visible, unprotected sections with shared body geometry support one
chain of up to three levels or independent two-level chains. Two chains sharing an owner and
layouts with three or more chains need an active break in each chain. A break at the first body
paragraph can stay dormant when a later chain has an active break from the same owner.
Named regions become bookmarks. Other nesting, incompatible descendants,
other stories, tables, headings, section-entry controls, active break-after or column breaks,
and page masters or restarts use direct breaks and sections.

Editable horizontal grids need Word-compatible metrics, explicit base height and zero ruby
height. Snap flags inherit and reset. Disabling the grid clears inheritance and omits validated
cached options. Loss permission covers centering, ruby baselines, visible or printed rules and
snapped body paragraphs with exact, non-100% proportional or above-pitch minimum spacing.
Margins, spacing and representable pitch survive. `MsWordCompGridMetrics=false` also affects
non-grid CJK metrics.

`TreatSingleColumnBreakAsPageBreak=true` preserves qualified later column breaks before body
paragraphs. They start pages in one column and advance columns after widening. Loss permission
covers leading single-column breaks, single-column break-after at body boundaries and breaks
before tables. With `false` or omission, single-column breaks stay dormant and preserve flow.
Loss permission covers explicit `false` or omission at affected body boundaries. Supported
multicolumn breaks stay native.

`text:page-sequence` retains blank pages, masters, ordered page-anchored
drawings and named-frame links. Flowing body blocks are incompatible.
Unsupported drawings and anchors require loss permission.

#### Margins, gutters and borders

Mirroring swaps side margins and gutters on even pages. Mixed policies warn and keep the first.
Mirrored top gutters warn and fold into the top margin, preserving insets. Native margins subtract
ODF's included gutter to preserve body area and columns. `style:margin-gutter` and
`loext:margin-gutter` inherit through page defaults and reset at zero. Writing direction sets the
side unless `GutterAtTop` applies. Nonnegative gutters must fit their binding margin. Geometry fits
the 22-inch/twip limits. Negative margins warn and become zero. Unsupported flow needs loss permission.

Body insets include full border widths and padding. Solid, dashed, dotted and
[supported double borders](#character-and-paragraph-formatting) stay editable.
Word uses one offset origin, with padding for text-relative distances or
margins for page-relative distances. Incompatible offsets or unequal mirrored horizontal insets
require loss permission. Body insets stay exact and border distances can change. Equal black
lower-right shadows stay editable when offsets match each stroke within half a twip. Other
shadows require loss permission. Omitting a single unblurred physical shadow keeps its insets.

#### Columns, sections and protection

Named sections keep bookmarks and region links. Equal columns/gaps and positive weighted columns
with adjacent indents become sequential native sections. Unstyled nested sections use one column
and restore enclosing columns. Native sections flatten nesting with the saved layout. Continuous
and page boundaries attach to paragraphs or a one-twip carrier after a table. Final columns can
restore directly. Native sections allow 32,767 columns and Word's editor supports 45. Unequal
columns store an explicit count and fixed widths. Later margin or gutter edits can resize weighted
columns differently.
[Word's explicit count requirement](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/ef7027d4-e05d-473b-8777-dcc2aee91935).

Active separators require loss permission. Word centers solid black rules between occupied
columns. Width, pattern, position and extent can differ, especially with asymmetric indents or
layouts. Disabled and zero-size separators stay off. Column breaks override separator-only changes.

Password-free protection keeps locked and editable body regions across text, lists, tables and
supported column boundaries. Regional policies include defaults, nested exceptions and adjacent
or terminal locks. Word can split nested ranges into independently unlocked fragments. Password
keys, empty ranges and cell, secondary-story or history protection require loss permission.

Different automatic masters, side-only pages, outer indents, unbalanced columns, conditional,
hidden or linked sections, cell column/page changes and incompatible boundaries require loss
permission. Cached section text survives without fetching links. Invalid, cyclic or missing
references and unrepresentable geometry fail.

#### Page backgrounds

One opaque full-page background becomes editable page color. Master-linked automatic drawing-page
fills override local fills and warn on color conflicts. `transparent`, drawing `none`, zero
opacity and empty background images without local fills clear the page. LibreOffice documents and
those declaring `PrintPageBackground` can use default paragraph shading as fallback paint.
Lossy conversion blends a qualified translucent full-page solid drawing fill against white.
The fill needs an explicit color and no competing background. Other translucent fills use a
solid-color fallback. Mixed colors, border-clipped fills, unqualified
linked styles and nonempty background images require loss permission. `PrintPageBackground` is
inactive without paint. With paint, it requires loss permission and Word uses its own preference.

### Headers and footers

Headers and footers keep ordinary, left and first variants with local links and images.
Missing variants use the ordinary story. Absent and disabled stories clear inheritance.
Unused parts retain disabled content. Master changes control first-page activation.
Continuous column sections inherit prior stories. Paragraphs, lists, tables, pictures,
headings and navigation keep declaring-part styles and separate heading counters.

Native margins, borderless tables and one-twip carriers preserve fixed and minimum heights,
body gaps, indents and dynamic spacing. Story and body content need positive height.
Nonzero outer margins, borders, backgrounds, padding, page or column controls, notes and
variable updates require loss permission. Automatic next-master changes to different stories
are unsupported.

### Footnotes and endnotes

Body notes keep editable references, cross-story links, separate parts, custom marks,
supported number formats and starts, continuous numbering and footnote page restarts.
Defaults count from one, with decimal footnotes at the page bottom and lower-Roman endnotes
at the document end. Each repeat gets its own ID and body. Custom marks leave counters unchanged.

`text:citation-body-style-name` styles the body reference and `text:citation-style-name` styles
the note mark. Existing paragraphs keep their styles. Qualifying named `text:default-style-name`
styles supply new note paragraphs through the native Footnote Text or Endnote Text style.
With loss permission, newly inserted notes inherit contextual spacing. Writer can keep direct spacing
on previously inserted notes after a later edit to the named style.
Conflicting style names or incompatible parent layout leave the editor's native insertion behavior.
When Writer opens DOCX, citation size and endnote pagination can differ from ODT.
A LibreOffice `meta:generator` selects a zero-based start offset. Other inputs use the
declared first number. Page restarts begin at one.

`NoGapAfterNoteNumber=true` uses native spacing. Lossy conversion omits a visible automatic
hanging number gap and keeps the note, indent and authored whitespace. `FootnoteInColumnToPageEnd`
uses Word mode 15 and one note column per section on single-column pages with multicolumn
sections. Multicolumn pages, positive hyphenation zones, disabled external leading and enabled
page-start spacing need loss permission with this policy.

Section/chapter configurations, note masters, affixes, synchronized letters, continuation
notices, nested notes and notes in headers and footers require loss permission. Inline pictures
survive. Floating pictures become inline with loss permission. Unlabeled fixed-size opaque
solid rectangles at the inline baseline retain paint and size as SVG pictures when stroke,
shadow and transform are absent. Other shapes, groups and text frames keep ordinary label
text with loss permission.

Complete page-layout separators preserve solid or disabled paint, RGB, thickness, alignment,
spacing and 0–100% body-relative width in 0.1% steps. The first selected body layout supplies
the rule for ordinary and continued notes, including documents with no notes yet. Conflicting
layouts, patterns, incomplete declarations and unsupported percentages require loss permission.
Zero maximum footnote-area height means unbounded. Finite caps are unsupported.

## Comments

Main-story points and ranges, including spans across paragraphs and tables, stay editable.
Repeats get distinct bodies and IDs. Comment paragraphs and lists keep supported spans, links,
bookmarks, fields and PNG/JPEG/SVG pictures. Native style edits leave resolved comment formatting fixed.

These Writer comment forms stay editable with plain comment bodies. The first three forms use
top-level body paragraphs.

| Form | Anchor |
| --- | --- |
| Resolved comment | Unique anchor. Absent or false resolution stays open. |
| Point thread | A named root immediately followed by consecutive unnamed replies at the same point. Up to three replies qualify in either an open or a resolved thread. |
| Range thread | One reply can enclose the named root's plain text range. One open named root and one open named reply can share either boundary, with direct plain text extending one range at the other. For two to eight replies on the same range, the root starts first or last. End markers can follow the opening order or its exact reverse, as in Writer resaves. Three or more replies require plain text. A two-reply range can include up to two direct text-only styled spans or one direct tab between plain text. |
| Table-cell thread | A direct paragraph in an unmerged, nonrepeated cell of a top-level body table. A point thread supports up to three replies and the first can be named. Up to three replies can share a range with up to two direct text-only styled spans. Two or three replies follow the range-thread marker rules. A range can include up to two direct tabs with two replies, or one with three replies. Each tab needs text on both sides, with plain text between the tabs. |

Replies reference the root's name. The root and replies have the same resolution state,
except that four replies over a plain body range can carry independent completion states.
Threads with any resolved comment normally require justified shrinking in Word mode 15.
A plain body range with four replies and mixed completion can also use mode 14 when
external leading and justified shrinking are explicitly disabled. The mode-14 profile
excludes lists, regions, explicit page sequences and page-wide footnotes. Drawings, positive paragraph
hyphenation zones, deferred list tabs and enabled page-start spacing exclude the mapping. A resolved body thread also requires table-free body layout.

Other replies and resolved comments require loss permission.

Authors and initials allow 255 and nine UTF-16 units. Missing authors become empty strings.
Initials and typed dates keep their presence or absence. Dates require four-digit positive
years, and hour 24 advances to midnight with fractions and offsets intact. Invalid values fail.

Ranges need unique names and must stay in one story. Points can repeat names. Unmatched ends are ignored.
Across repeats, extra starts become points and extra ends are omitted with a warning. Anchors
in notes, headers, footers, text frames or comments are omitted with loss permission, which is
also required for unmapped blocks, box geometry, initially open boxes and date captions.

These profiles apply to plain inline deletions in ordinary body paragraphs. A Writer helper at
a historical range start must have no live annotation or document reference.

| Anchor | Supported deletion profile |
| --- | --- |
| Contained | One point or nonempty range strictly inside the deletion, or two distinct Writer points separated by text. |
| Contained range and point | A complete historical range starts at an obsolete Writer bookmark from an earlier annotation name. One separate point can sit on either side, with text between them. |
| Crossing | A Writer helper starts a range in a once-used deletion, ending in the same live paragraph. Two ranges may share a surviving start and end at distinct positions. Two deletions can each hold one start if the first range ends before the second deletion. |
| Crossing with points | One crossing range and one or two distinct interior points separated by text share a deletion. |

A crossing helper can sit between two direct text-only styled spans. The live start can be
direct or in an annotation-only styled span, and surviving text can use a separate styled span
before the direct end. Supported formatting survives. Other boundary anchors and mixed deleted
content require loss permission.

Accept removes contained comments and keeps surviving crossing ranges. Reject restores
contained anchors with deleted text and crossing starts by annotation name.

## Tracked changes

Main-story and note insertions and paragraph-based deletions stay editable. Authors are required.
Typed dates and authors follow the [comment limits](#comments). Changed paragraph marks preserve
joins and restored breaks across paragraphs and repeated cells. Deleted content keeps supported
spans, links, fields and PNG/JPEG/SVG pictures. Editors may add a caret paragraph to an empty story.

A once-used leading deletion of two plain body paragraphs keeps both under one review decision.
The first and empty join use the survivor's style. The second can keep a named style differing
only in alignment, left indent and spacing before.

One Writer move of a plain body paragraph across its immediate neighbor stays a single review
decision in either direction. A source point and whole destination paragraph must share move identity,
text and attribution. Moved and surviving default or Writer Standard paragraphs allow up to
512 printable ASCII characters with ordinary single spaces and need an empty same-style
deletion join. An upward move can keep a separate inline insertion after the surviving source
text. Other moves keep supported insertion and deletion histories with loss permission.

Ordinary paragraphs in visible default, first-page and even-page headers and footers keep separate
local insertions, deletions and marks. Word uses document-wide recording. Conflicting story settings
require loss permission.

Native row revisions cover unmerged, unrepeated body rows outside headers with shared cell
attribution and `loext:text-changes-only=false`. Deletion needs one plain deleted paragraph per
cell. Insertion needs exactly one U+200D at the end of the first cell's insertion and zero or one
plain insertion in each other cell. Other row changes keep supported text history with loss permission.

Deleting a plain middle item in a top-level body list keeps decimal numbering with a period.
The removed and empty join paragraphs need matching list and paragraph styles. The change
point starts the next plain item. Rejecting the deletion uses one native counter through the
restored item and contiguous plain same-style items, up to an ordinary explicit restart or
list end. One explicit backward continuation can extend into a second matching ordinary root
list. Other suffixes keep editable deleted text under surviving numbering. Explicit historical
restarts, nested lists, overlaps, unresolved continuations and incompatible change points
require loss permission. A qualified restart keeps historical numbering as a separate
Word review decision. Other restarts keep the surrounding counter.

Character-format changes with a prior text style use native run-property revisions within
one ordinary paragraph. Reject restores prior run properties. One change can produce separate
editable run and paragraph-mark revisions.

`text:track-changes` controls future recording and defaults to true in a tracked-change
declaration. Markup defaults to shown. See [`ShowRedlineChanges`](#editing-view-and-saved-state).
Empty `RedlineProtectionKey` leaves tracking unlocked. A nonempty key needs loss permission
and keeps recording without the lock.

Ranges must balance within a story. Marks without scoped declarations are ignored.
Crossing repeats, overlapping paragraph-mark attribution, empty deletion bodies, unattached changes,
unsupported formatting history and tracking inside comments or other page-story content require
diagnosed fallback. So do other mixed, overlapping or structural histories and comment anchors
outside the [supported comment profiles](#comments).

One plain inline deletion in an ordinary main-story paragraph can keep static string user
getters and wholly contained bookmark points and ranges in one revision. Nested and overlapping
ranges keep separate endpoints. Word can keep a point bookmark at the deletion boundary on
acceptance. Bookmarked deletions need one source use, and every getter and bookmark in a
mixed fragment must qualify. Dangling references, markers crossing the deletion boundary,
deleted notes and other variable bindings require loss permission. A once-used plain
inline deletion can keep a single interior point comment and one static string getter
in either order with loss permission. Word can keep the historical cache after a
variable edit and rejection, even while the getter stays bound to its declaration.
Writer can divide the deletion into separate review actions on DOCX import.

## Fields, properties and indexes

Fields keep authored caches, request live recalculation by default and lock fixed fields. Invalid flags, typed
values and markup in character-only fields fail.

`FieldAutoUpdate` is inactive without refresh-dependent fields. Manual refresh keeps caches for
body bookmark text references, simple variables, sequences and sequence-value references.
Automatic editing refresh, secondary stories and manual refresh mixed with live pagination or
metadata require loss permission.

| Source field | Native mapping and limits |
| --- | --- |
| Page number/count | `PAGE`/`NUMPAGES` with numbering switches. Adjacent or adjusted pages use diagnosed caches. |
| Bookmark/note reference | `REF`/`PAGEREF`/`NOTEREF` for text, citation, page or direction, including forward targets. Missing targets or unsupported formats use diagnosed caches. |
| Date/time | `DATE`/`TIME` with scoped Gregorian pictures, language and color. Optional typed XML values are independent of caches. |
| Metadata | Built-ins or `DOCPROPERTY`, with fixed/live state and caches even without `meta.xml`. [Document properties](properties.md) |
| Simple string variable | Main-body string literal `SET`. Display/getter `REF` binds to the last preceding assignment. |
| Static string user variable | `docVars` and `DOCVARIABLE` with cross-story getters. |
| Basic sequence | `SEQ` for basic ODF/OpenOffice increments, repeats and nonnegative resets with Arabic, Roman or Latin numbering. Bookmarks and `REF`/`PAGEREF` bind named value, page and direction. |

Page and reference fields cover body text, spans, links, lists, cells, secondary stories and
notes. Repeated identities bind to the first copy and warn. Gregorian pictures support two- or
four-digit years, numeric or named months, days, weekdays, hours, minutes, seconds and AM/PM.
Picture literals escape separately from field arguments. Adjustments, alternate calendars, elapsed
or fractional seconds, automatic ordering, conditional styles and literal apostrophes use caches.

Caches cover computed, numeric or temporal variables, chapter-dependent sequences, caption/chapter
projections, interactive inputs and simple getters before assignment or outside the main body.
Updates in omitted structures or outside the main body invalidate definitions. Missing or duplicate
declarations and type conflicts fail. Hidden setters and case-safe aliases bind despite caches.
Editing a `SET` updates bound `REF` fields. Inserting a setter preserves bindings.

Document-wide TOCs select headings, named paragraph styles or both. Heading fields keep outline
bounds, applied outlines and hyperlinks. Style fields include automatic and contextual variants.
Disabled selectors have no effect. Word's 255-character argument holds comma-separated style names and
levels. Word regenerates with its list separator. Within the selected depth, mixed selection needs native style
outlines matching source heading levels. Headings matching both rules use the outline level.

Loss permission covers style classes, ambiguous names, `Normal` (including unstyled paragraphs),
secondary-story styles and levels beyond the selected depth or Word's nine-level limit. It also
covers marks, chapter scope, margin-relative entry tabs, other index families, nested indexes,
secondary-story or cell indexes, and non-paragraph caches.

Level templates keep links, dotted right-edge page numbers and one contiguous range without page
numbers. Matching outlined styles allow decimal chapter numbers plus a space. Generated styles
use Word TOC level names, inherit compatible formatting and copy custom tabs. Word supplies the
right-edge tab. With custom stops, page-number regeneration needs one dotted right tab in the
first saved entry. Conflicting level styles and other recipes require loss permission. Unsaved Writer `Contents` styles
inherit `Index` with 5 mm indent steps. Unsaved `Index Link` is a plain link. Declared styles
retain authored formatting.

Titles stay outside TOC fields. Nonempty creation titles require loss permission. Clean, unlocked
fields retain saved text, tabs, formatting, links, nested fields and stale entries. Nested live fields
start clean. Empty caches use one-twip carriers. With loss permission, unsupported generation keeps
supported caches as ordinary content. Indexes follow section protection.

## Loss policy and working set

**With `AllowLossy`, unknown blocks and inline elements can lose their entire subtree,
including cached text.** Recognized author, sender, file, template, sheet, chapter,
page-continuation and database fields retain literal cached text and formatting with a
warning. Their fixed flags and character-only content must be valid.

Other embedded objects, live user-context and database fields, and general
computed dataflow remain unsupported.

See the shared [failure outcomes](memory.md#streams-and-outcomes),
[working sets](memory.md#what-the-library-admits), [delivery checks](qualification.md)
and [reference evidence](conversion-baseline.md#report-separate-evidence-levels).
