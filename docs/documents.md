# Text-document conversion: ODT → DOCX

Use `TextDocumentConverter.ConvertAsync` with ODT input and DOCX output.
See the [usage example](../README.md#use-the-library) and
[stream, failure and ownership contract](memory.md).

The profile accepts ODF 1.2, 1.3 and 1.4 ZIP32 packages with matching
mimetype and manifest identities, safe XML, and validated paths and CRCs.
Encryption and ZIP64 fail. Empty script and event registries are accepted.
Script code, event bindings and unknown registry content require loss permission.

## Document settings

Optional `settings.xml` maps the following settings to native DOCX policies.

| Source setting | Native behavior |
| --- | --- |
| `InBrowseMode` | Web or print view |
| `ShowRedlineChanges` | Show or hide revision markup. History and comment visibility are independent. |
| `LoadReadonly` | `true` recommends opening read-only. `false` uses ordinary editable opening. |
| `ProtectForm` | Retain form-protection mode while keeping unprotected sections editable |
| `ProtectBookmarks`, `ProtectFields` | `false` uses native editing defaults. `true` requires loss permission. |
| `EmbedFonts` | Retain the font-embedding policy for a future editor save |
| `EmbedSystemFonts` | Include or exclude common system fonts independently of the embedding switch |
| `AddExternalLeading` | External font leading, through the inverse `noLeading` switch |
| `UnxForceZeroExtLeading` | Inactive when `false` or when `AddExternalLeading=false`. Otherwise it requires loss permission and keeps the native external-leading policy. |
| `MsWordUlTrailSpace` | Underline trailing spaces |
| `MsWordCompTrailingBlanks` | `true` uses native Word trailing-space alignment and underlining. `false` requires loss permission. |
| `DoNotJustifyLinesWithManualBreak` | Suppress justification of lines ending in a manual break |
| `JustifyLinesWithShrinking` | Enables Word mode 15 for justified paragraphs and reusable paragraph styles. `false` uses legacy justification. A conflicting layout mode requires loss permission and keeps the authored alignment. |
| `UseVariableWidthNBSP` | `false` uses Word's native fixed-width nonbreaking spaces. `true` requires loss permission and keeps the original characters. |
| `MinRowHeightInclBorder` | `true` uses Word's native row sizing for supported border layouts. With `false`, affected fixed or minimum rows require loss permission. Automatic rows ignore the flag. Unqualified adjacent borders require loss permission and retain the authored heights, cell padding and borders. |
| `AdjustTableLineHeightsToGridHeight` | Adjust table line heights to the document grid |
| `BalanceSpacesAndIdeographicSpaces` | Balance half/full-width spaces |
| `AddParaTableSpacing` | Word adds adjoining paragraph margins with `true` and takes the larger margin with `false` or when omitted. |
| `HeaderSpacingBelowLastPara` | Applies to the last paragraph in each active header or footer, outside tables. False or absence suppresses its after-spacing. True keeps its margin and adds proportional leading above 100%. Unresolved or unrepresentable leading requires loss permission. Named styles keep their margins. A direct override moves with its paragraph in Word. |
| `AddParaTableSpacingAtStart` | `true` uses Word’s default before-spacing behavior at supported page, column, and story starts. `false` requires loss permission. |
| `AddParaSpacingToTableCells`, `AddParaLineSpacingToTableCells` | `true` uses native paragraph and line spacing at the bottom of table cells. `false` requires loss permission. |
| `UseFormerLineSpacing` | `false` uses native proportional spacing between paragraphs. `true` requires loss permission. |
| `PropLineSpacingShrinksFirstLine` | `true` lets reduced proportional spacing shrink the first line. `false` requires loss permission. |
| `GutterAtTop` | Place declared page gutters at the top. Omitted widths stay zero. |
| `PrinterIndependentLayout` | `disabled` uses printer metrics. `high-resolution` uses device-independent layout. |
| `TabsRelativeToIndent` | Legacy custom-tab origin when no ODF paragraph-default origin is declared |
| `AlignTabStopPosition` | `true` uses native Word tab layout in centered and right-aligned paragraphs. `false` requires loss permission. |
| `IgnoreFirstLineIndentInNumbering` | `true` ignores the paragraph first-line offset on numbered lines. A Writer configuration group with neither this flag nor `ConsiderTextWrapOnObjPos` uses the same policy. |
| `ApplyParagraphMarkFormatToNumbering` | `true` lets the paragraph mark supply label formatting. With `false` or omission, conflicting mark properties require loss permission. |
| `DoNotResetParaAttrsForNumFont` | `false` uses native label formatting. The paragraph-decoration inheritance requested by `true` requires loss permission. |
| `ListLabelAlignmentIgnoresDirection` | `false` mirrors modern list alignment with paragraph direction. `true` keeps physical alignment. A mixed-direction level requires loss permission and keeps one editable list with relative alignment. |
| `IsKernAsianPunctuation` | Permit punctuation kerning when run kerning is enabled |
| `CharacterCompressionType` | 0 disables compression, 1 compresses punctuation, and 2 also compresses Japanese kana. |
| `CollapseEmptyCellPara` | `true` uses native collapsing of empty trailing cell paragraphs immediately after nested content. `false` requires loss permission. |
| `RsidRoot`, `Rsid` | Retain the original and saved revision-session IDs in the document table |

Flags use Boolean values. `PrinterIndependentLayout` takes a string,
`CharacterCompressionType` takes a short, and revision IDs use signed
32-bit storage with unsigned ordering. XML whitespace is accepted.
Missing settings add no policy. Malformed or duplicate settings fail.
Recognized older producers select physical list alignment when their Writer
configuration group omits `ListLabelAlignmentIgnoresDirection`.

| Other settings | Accepted policy or fallback |
| --- | --- |
| Revision sessions | Zero IDs, sessions preceding the root, and Writer-specific run or paragraph markers require loss permission. |
| View area | Four signed 64-bit coordinates set to zero use the native default. Nonzero or incomplete rectangles require loss permission. |
| Printing | Empty `PrinterName`, `PrinterSetup` and `PrintFaxName` use native defaults. The defaults enable `AllowPrintJobCancel`, `PrintTables`, `PrintLeftPages` and `PrintRightPages` and disable `PrinterPaperFromSetup`, `PrintPaperFromSetup`, `PrintReversed`, `PrintProspect` and `PrintProspectRTL`. Other values require loss permission. |
| Drawing print policy | The last `PrintDrawings` or `PrintGraphics` declaration determines Writer's shared Boolean preference. `true` uses Word's native print defaults. `false` requires loss permission. The objects remain editable and printing follows Word's application preferences. |
| Annotation printing | `PrintAnnotationMode` accepts short values 0–3 when the source contains no comments. Other values or documents with comments require loss permission. Word's print markup settings apply to retained comments. |
| Hidden text printing | `PrintHiddenText=false` uses Word's default print policy. `true` is inactive without hidden-text styles or fields. With hidden-text declarations, `true` requires loss permission. Supported hidden content stays editable. |
| Blank-page printing | `PrintEmptyPages=true` uses native printing. `false` requires loss permission with numbered page restarts that can insert a blank page or left/right-only layouts. Authored blank pages remain printable. |
| Other print settings | `PrintBlackFonts=false` preserves authored colors. Forced black printing requires loss permission. The defaults `PrintControls=true` and `PrintTextPlaceholder=false` are accepted. Their opposites require loss permission when the corresponding content is present. Form controls and text placeholders require loss permission. |
| Endnote placement | `ContinuousEndnotes=true` uses native continuous flow. `false` requires loss permission with endnotes. Endnotes remain editable in Word's native flow. |
| Database | Empty names and commands and command type zero use native defaults. Other values require loss permission. `EmptyDbFieldHidesPara` is inactive without database display fields. Lossy conversion keeps database caches and their paragraphs. |
| Master links | `SaveGlobalDocumentLinks` is inactive in ordinary ODT. Enabled `text:global` requires loss permission. Master-document packages are outside the profile. |
| Link refresh | Writer uses the editor profile on import. The stored `LinkUpdateMode` accepts short values 0–3. Linked sections require loss permission and retain their cached text. |
| Synchronized labels | `IsLabelDocument=false` uses ordinary document editing. `true` requires loss permission. |
| Printer metrics | `low-resolution` retains device independence with a warning about virtual-printer resolution. |
| Retired Writer flags | Writer ignores the Boolean values of `UseOldPrinterMetrics` and `OutlineLevelYieldsNumbering`. |
| Section protection | Protected body sections require `ProtectForm` enforcement. Explicitly disabling it requires loss permission. |
| Fields | `FieldAutoUpdate` is inactive without refresh-dependent fields. Explicit manual refresh preserves editable caches for body text bookmark references, simple variables, sequences and sequence-value references. Automatic editing refresh, other stories and manual refresh mixed with live pagination or metadata fields require loss permission. |
| Chart refresh | `ChartAutoUpdate` is inactive in documents without charts. Editable Writer charts and their refresh behavior require loss permission. Lossy conversion retains supported preview images. |
| Drop caps | `DropCapPunctuation` affects drop-cap sizing. Drop-cap declarations require loss permission. Lossy conversion retains paragraph text. |
| Equation alignment | `MathBaselineAlignment` is inactive without formula objects. Documents with linked or inline equations require loss permission and use native Word math alignment. |
| Paragraph border spacing | False or omitted `InvertBorderSpacing` includes side borders, padding and supported border shadows in text indents. True keeps the authored indents. The setting is independent of cell borders. |
| Floating frames | Interacting drawings use native Word anchor offsets when the authored flags agree with the document's layout mode. Legacy modes shift the origin and mode 15 uses the unshifted origin. Offset mismatches, negative paragraph-relative placement of wrapped drawings in mode 15, and vertical offsets beside wrapped frames and tables require loss permission. |
| Drawing positioning | Word uses the modern `UseFormerObjectPositioning=false` spacing policy. Legacy positioning requires loss permission for a floating drawing positioned from the top or middle of a paragraph. Writer configuration groups default to legacy positioning when the flag is omitted. |
| Drawing wrap influence | `ConsiderTextWrapOnObjPos` leaves the placement of inline and unbounded wrap-through drawings unchanged. In top-level body tables, flow-constrained drawings with paragraph-relative offsets use native placement when the flag is off or the drawing wraps through. Other arrangements follow the cell rules below or require loss permission. |
| Floating drawings in cells | With wrap influence enabled, `ForceTopAlignmentInCellWithFloatingAnchor=true` uses Word mode 14 for paragraph-relative wrap-through drawings that fit within an aligned body cell. The same mode handles confined square wrapping with wrap influence enabled. The native switch keeps the authored cell alignment. Possible overlaps from outside the cell, incompatible drawing combinations and mode 15 require loss permission. |
| Former text wrapping | `UseFormerTextWrapping` is inactive without floating drawings that wrap text. Wrapped floating drawings require loss permission and use native Word wrapping. |
| Dynamic wrap threshold | `SurroundTextWrapSmall` affects floating dynamic wrap. `style:wrap-dynamic-threshold` accepts a non-negative length and applies when the same element declares `style:wrap="dynamic"`. Floating dynamic wrapping requires loss permission and uses two-sided square wrapping. |
| Inline drawing line height | `MsWordCompMinLineHeightByFly` is inactive without inline drawings. Element anchors take precedence over graphic styles. Possible inline drawings require loss permission and use native Word line height. |
| Whitespace line height | `IgnoreTabsAndBlanksForLineCalculation` is inactive in ordinary text with uniform Latin metrics or without affected whitespace. Ordinary authored line breaks separate these checks. Paragraphs with inline objects or opaque content can still require loss permission. The fallback retains whitespace and run formatting. |
| Hidden text line height | `IgnoreHiddenCharsForLineCalculation=true` uses Word's native hidden text on ordinary mixed lines. Both values work when hidden metrics fit the visible line or match a blank line. Fully hidden paragraphs and unqualified metrics require loss permission. The fallback retains editable hidden text. |
| Inline frame clipping | `ClipAsCharacterAnchoredWriterFlyFrames=false` is supported. Enabled clipping requires loss permission when an inline frame may be present. The fallback keeps authored widths. |
| Floating picture clipping | `ClippedPictures` is inactive for supported still images and inline pictures. Possible floating animations and image placeholders require loss permission. Supported picture data keeps its authored dimensions. |
| Table row keeps | `TableRowKeep=true` uses native keep-with-next for ordinary body rows. A keep on the first paragraph of a row's first cell requires loss permission with `false` or in a nested table, cell section or secondary story. The fallback retains paragraph keeps. |
| Drawing capture | `DoNotCaptureDrawObjsOnPage` is inactive for inline and page anchors. When omitted, declarations of `ConsiderTextWrapOnObjPos` and LibreOffice files without a configuration group use page capture. Other Writer configurations default to unbounded placement. Page capture after edits, unconstrained character-relative origins, flow-constrained page positions and unbounded table-cell anchors in mode 15 require loss permission. |
| Off-page positioning | `DisableOffPagePositioning=true` keeps authored offsets for free, wrap-through body drawings even with page capture enabled. Other wrapping keeps its capture policy. Unqualified story anchors, text-flow constraints and the existing character-origin and mode 15 cell limits require loss permission. |
| Background drawing paint | `BackgroundParaOverDrawings=true` matches Word’s paragraph and cell shading order for drawings behind text. False or absent values require loss permission when both features occur. Table or row fills supplied to cells also require loss permission with drawings behind text. |
| Frame paint clipping | `SubtractFlysAnchoredAtFlys` is inactive without drawing frames or with only ordinary inline body frames. Floating frames and frames in other contexts require loss permission for explicit values. Lossy conversion uses native paint order. |
| Header and footer paint | A body drawing behind text and a populated header or footer in use can overlap when Word lays out the document. This combination requires loss permission for either `PaintHellOverHeaderFooter` value and when the setting is absent. Lossy conversion keeps both editable and uses Word’s paint order. |
| Font selection | The unrestricted defaults are `EmbedOnlyUsedFonts=false` and `true` for `EmbedLatinScriptFonts`, `EmbedAsianScriptFonts` and `EmbedComplexScriptFonts`. Restricting embedding to used faces or excluding a script requires loss permission. These save settings are independent of [preserved font assets](#text-styles-and-navigation). |

Form protection, read-only advice, and change recording and visibility are independent.
Punctuation kerning requires active run kerning. Character compression works independently
of kerning. Pinned Writer ignores both native typography settings.

See [editor save settings](properties.md#editor-save-settings) for attribution and versions.

## Text, styles and navigation

### Inline text and annotations

Paragraphs preserve order, authored empties, Unicode and nested spans.
ODF XML whitespace collapses, and explicit spaces, tabs and breaks stay significant.
Writer's `loext:marker-style-name` maps supported character properties to the native
paragraph mark independently of the body text. Explicit list-level formatting takes
precedence. Numbered marker positions, unmatched bullet weight or posture, and
striking an automatic list tab require loss permission. The fallback retains text
and supported properties.

| Feature | Editable mapping and limits |
| --- | --- |
| Ruby | Editable above-base annotation with alignment and formatting. With loss permission, a below-base guide moves above, and complex bases such as links, fields and nested ruby keep ordinary base content with the guide omitted. |
| Two-line text | One group across adjacent formatted runs, with no brackets or matched `()`, `[]`, `<>` and `{}`. Requires Word compatibility mode 14 or later. An unbound East Asian face uses the Latin face. Other brackets are omitted with a warning. Unbroken Latin words and digits require loss permission because Word displays them on one reduced line. |
| Kumimoji | Combines up to five leading Han, kana, Bopomofo or fullwidth Latin letters and digits at one size. Later text stays ordinary. Unmapped glyphs, incompatible tracking or positioning, and markup within the prefix require loss permission and keep ordinary text. |

- **Visibility.** `text:display` keeps hidden (`none`), visible (`true`) and
  `condition` with `text:condition="none"`, including inherited resets. Hidden
  characters stay editable. Field and section visibility are separate.
- **Case.** `fo:font-variant` keeps normal and small caps, and `fo:text-transform`
  keeps uppercase and resets. Uppercase covers ordinary Latin, Greek, Cyrillic,
  Armenian and fullwidth letters, including Turkish dotted I. Sharp S, Georgian,
  ligatures, and accented Greek in Greek-language runs are outside the profile.
  Lowercase, capitalization, and active transforms with small caps need loss
  permission. Small caps still survive. `SmallCapsPercentage66=false` keeps
  Word's 80% display. The 66% policy requires loss permission.
- **Emphasis.** `style:text-emphasize` supports Asian-only filled circles above
  or below, hollow circles and accents above, and `none` resets. ODF script
  ranges select marks. Calligraphic dots, hollow circles or accents below, and
  active emphasis on mixed-script labels require loss permission. Pinned Writer
  drops added filled-circle marks on DOCX save.
- **Background.** Text and paragraph RGB fills and transparent resets inherit
  separately from cell shading. Headers, notes and labels use the same rules.
  Images and `draw:fill` need loss permission and leave any solid color. Pinned
  Writer can ignore an automatic paragraph's transparent reset over a colored parent.
- **Opacity.** `loext:opacity` and legacy `draw:opacity` support 0–100% in 0.001%
  steps using Word 2010 text fills and compatibility mode 14. Automatic color's
  0% sentinel stays opaque. Explicit RGB at 0% stays stored and invisible.
  Opacity-only styles bind color at use sites. Labels need a bound foreground.
  Editors can ignore opacity, freeze automatic fills on export or reset opacity
  on color edits.
- **Relief and outline.** Embossing, engraving, outline and resets stay editable.
  Relief plus outline keeps relief with loss permission. Opacity plus outline
  carries opacity on the stroke. A conflict between relief and opacity keeps
  opacity and any outline with loss permission.
- **Shadow.** `fo:text-shadow` retains one shadow with signed physical offsets,
  optional blur, and sRGB or resolved foreground. `none` resets it. Outline can
  coexist. A conflict with relief keeps relief unless opacity takes precedence.
  Lossy conversion keeps the first shadow in a stack, uses a supplied sRGB
  fallback for ICC, and uses black for automatic foreground. Relative or device-dependent offsets
  and system colors require omission. Pinned Writer uses a preset shadow.

### Styles and fonts

Named parents resolve within their family. Automatic styles and font aliases use
their declaring part, with aliases falling back from content.xml to styles.xml.
Missing references, duplicates and inheritance cycles fail.

Named paragraph next-style links support forward references, self-links and cycles.
An omitted link continues with the same style. Automatic paragraphs use their common
parent's link. Explicit automatic or nonparagraph links require loss permission.
Native named paragraph styles retain parent links and inherited vertical margins.
Explicit resets and local automatic margins override the parent. Other paragraph
and character properties retain resolved values.

Word text style names must be nonempty, fit within 253 UTF-16 units, and omit
surrounding whitespace, tabs, carriage returns and ASCII commas. Lossy conversion
uses a distinct compatible name and keeps the style bindings. Generated style
labels fit the same limits. Table captions retain their authored names.

Declared faces and direct script-specific names retain roman, swiss, modern, script,
decorative and fixed/variable pitch hints. Direct hints need a name on the same
property element. Matching names merge complementary hints. With loss permission,
conflicts keep the first native hint or the alias. System-family selection is
unsupported.
Blank and omitted families can resolve through an embedded font. With neither a
family nor a usable source, loss permission leaves the font to direct or inherited selection.

Embedded static TrueType and CFF OpenType fonts retain their bytes, aliases and
regular/bold/italic/bold-italic bindings. Omitted family names, linking flags and
character maps come from the font. Explicit descriptors must agree. Container bounds
and checksums are validated without glyph decoding. Unused assets remain unbound,
identical alternatives share a binding, and competing assets retain their files
with a warning about selection. Variable/CFF2 fonts, collections, web-font containers,
unsupported descriptors and fonts lacking a Unicode family or Unicode/symbol map
require omission. Original permissions and subsets stay intact. Editor resaves can
rewrite the font data.

### Character and paragraph formatting

| Formatting | Supported subset |
| --- | --- |
| Runs | Latin/East Asian/complex font families or aliases, 1–1638 pt sizes, bold/italic and resets, RGB/automatic color, underline, single and double strikethrough |
| Run placement | Superscript/subscript, percentage offsets, relative heights and baseline resets |
| Paragraphs | Horizontal LTR/RTL direction, alignment, spacing, indents, mixed-script autospace, keep controls and paired widow/orphan limits |
| Tabs | Left/center/right stops, explicit dot alignment with Latin `en-US`, native leaders and global default interval |
| Lengths | pt, in, cm, mm, pc, rounded to half-points/twips |

Underlines support RGB or font color, single solid, dot, dash, long dash, dot-dash,
dot-dot-dash and wave at automatic or bold weight, and double solid or wave.
Single solid can skip interword spaces. Other whitespace, weight and double-line
combinations require loss permission. Numeric and other named widths fall back to
automatic. Fixed colors bind at use sites. Named styles keep pattern and weight,
allowing stable font-color resets.

Strikethrough supports single and double solid lines at automatic weight, with
continuous spacing and font color. With double lines present, the resolved effect
binds to runs and labels for inherited switches and resets. Other patterns, colors,
widths, word-only lining and glyph substitutions require loss permission and keep
the text and solid line count.

Paragraph styles support editable RGB solid, dotted, dashed and double borders,
side overrides and resets. Word rounds stroke widths to eighth-points and border
distances to points. Insets over 31 pt, independent adjacent edges, partial box
overrides that Writer resolves differently, and unbound vertical padding require
loss permission. Explicit inner stroke, gap and outer stroke widths override the
generic double-border width and set the paragraph inset. Equal and matching
thin/thick presets stay editable. Other combinations require loss permission
and use an equal double border with a similar total width. Component widths
are inactive on other stroke styles. Pixel widths fall back to the generic
double-border width with a warning.
Black, unblurred lower-right shadows with equal offsets matching the width of
all four single-line borders stay editable. Other shadows require loss
permission and are omitted. Widths outside Word's editing choices require loss
permission and retain the authored size in the package.

### Text flow

With `AutoFirstLineIndentDisregardLineSpace=true`, `style:auto-text-indent`
uses editable first-line indents in character units. Japanese and Korean
use one character. Other supported language settings use two. A reset
restores the inherited or explicit length. Without a Writer configuration group,
automatic indentation also uses font metrics. With the flag off or omitted in
a configuration group, it follows line spacing and requires loss permission.
Independently styled runs, opaque leading content, numbered starts,
and drawing labels also require loss permission.

Automatic hyphenation inherits by paragraph and story. Explicit resets and
unselected paragraphs stay disabled. These document-wide policies require agreement
across enabled paragraphs:

| Property | Supported values |
| --- | --- |
| `fo:hyphenation-ladder-count` | `no-limit` or 1–65,535 consecutive lines. The default is unlimited. |
| `loext:hyphenation-no-caps` | Allow or prevent hyphenating all-capital words. The default allows it. |
| `loext:hyphenation-zone` | `no-limit`, omitted (both native zero), or 1–31,680 twips. Word substitutes 360 twips for zero and drops it on reexport. Positive zones require mode 12 or 14 in Word. |

Conflicts omit only the affected policy in lossy mode. Unused styles and generated
paragraphs do not select policies. Character, table and list-label policies and
unmapped hyphenation limits require loss permission. Writer's ordinary default
paragraph limits are accepted when no paragraph or drawing label style enables
automatic hyphenation. Break positions depend on the reader's dictionaries.

`HyphenateURLs` is inactive without automatic hyphenation. When paragraph styles
enable it, either flag value requires loss permission. The fallback keeps text,
links and native Word hyphenation.

`fo:hyphenation-keep` supports `auto` or `page` for single-column pages.
`loext:hyphenation-keep-type="column"` covers columns. Keeping moves the word
unless `loext:hyphenation-keep-line="false"` moves one whole line. Used policies
must agree and require Word mode 15. A conflict with positive zones, disabled
external leading or enabled page-start spacing keeps the layout policy in lossy
mode. Page-only keeping on multicolumn pages and other regions are unsupported.
Writer interprets page-only keeping as column keeping and defaults to moving
the line.

Line numbering supports left decimal labels, intervals 1–100, offsets up to 22 inches, continuous
or per-page restarts, and a named character style. Paragraph inclusion inherits with explicit resets.
Missing intervals use 1; missing offsets use native automatic spacing. Active paragraph-local
restarts, other margins/formats, skipping empty lines, counting text boxes, separators and colliding
native role names require loss permission. Disabled numbering keeps no inactive parameters.
`text:line-number` is ignored unless the same property group enables numbering. Empty paragraphs
at section changes can still count differently. No pagination is calculated.

Custom tab sets replace the inherited set, including an empty reset. Physical
positions default to the leading indent. Word accepts up to 64 tab records per
set, including inherited clears, and resolved positions within ±22 inches.
ODF 1.4 paragraph-default
`text:relative-tab-stop-position` can select the outer margin and takes precedence
over a conflicting legacy setting with a warning. Paragraph-default
`style:tab-stop-distance` sets the global interval. ODF ignores these attributes
on ordinary styles. A cell-family default interval requires loss permission.
Writer's zero `loext:tab-stop-distance` in the default graphic style uses
the document interval for drawing labels. Other placements and positive
extension values require loss permission.
Writer's `TabOverflow` is inactive with automatic stops alone. `TabOverMargin`
and `TabOverSpacing` also affect automatic tabs. Applicable policies require loss
permission, including custom stops on live paragraphs that an edit can activate.
Lossy conversion retains the authored tabs and stops with native Word layout.

Character alignment supports `.` with explicit `en-US`. Word decimal tabs follow
the [host separator](https://support.microsoft.com/en-gb/word/use-decimal-tabs-to-line-up-numbers-with-decimal-points).
DOCX's [decimalSymbol](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.decimalsymbol)
controls field evaluation. Other delimiters need loss permission. Dot, hyphen,
underscore and middle-dot leaders override line style. Solid, dotted and dashed
single lines map to native leaders. Other patterns, double lines and separate
colors or widths require loss permission. A zero interval with an active tab or
a shifted automatic grid requires loss permission and retains authored stops and
the stored interval.

Paragraph `text-autospace` (`none`/`ideograph-alpha`), `style:line-break`
(`normal`/`strict`) and `style:punctuation-wrap` (`simple`/`hanging`) inherit and
reset separately. Readers select eligible punctuation from the text language.
Pinned Writer ignores autospace and line-break off requests and reverses
hanging-punctuation flags.

Latin, East Asian and complex-script language and font slots inherit independently.
Complex text runs activate Word's complex-script formatting when the source
has complex-script formatting. Runs with no inherited or direct complex size
use the document profile's initial size of 12 pt.
Full RFC tags override legacy language/script/country components. Country or
script without the language needs loss permission. Numbering labels need complete
locales. Writer's paired `none` language and country on the default graphic style
fall back to inherited language with a warning when a script or full tag is absent.

Complex-script size, weight and slant have independent native properties. East
Asian metrics use separate runs and styles. Unmapped scalars follow the preceding
script, initially Latin. Unrepresentable mixed-script list labels and note marks
keep Latin metrics in lossy mode. Explicit script-type overrides are unsupported.
[ODF script classification](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-style_script-type).

Named paragraph, character and cell styles resolve relative sizes and offsets
against their parent or family default, independently per script. The fallback
is 12 pt. Native half-point rounding happens after inheritance. Automatic/default
styles, list-level relative sizes and simultaneous size and nonzero offset need
loss permission. Simultaneous declarations keep the size. Native styles store
resolved values. Numeric weights 400/700 map to normal/bold. Other numeric weights,
oblique and fallback lists need loss permission, keeping the first family in a
list. Invalid weights fail.

Kerning and physical letter spacing inherit independently. Normal spacing resets
to zero. Physical spacing rounds to twips within ±22 inches. Pixels require loss
permission. Pinned Writer treats the nonzero native kerning threshold as enabled.

`style:text-position` inherits offset and height together. Bare `super`/`sub`
uses automatic alignment and sizing. Numeric offsets use the script's unscaled
height. Omitted height is 58% at nonzero placement and 100% at baseline. Explicit
height with automatic direction uses a 33% rise or 8% drop. Offsets and sizes
round once to half-points. Values outside ±22 inches or 1–1638 pt fail.
Relative placement binds at use sites. Unbound definitions and incompatible mixed
or unbound numbering labels cannot retain it. Defaults are Liberation Serif
12 pt, black, ordinary text and zero paragraph spacing.

`style:use-window-font-color` selects automatic color. A local RGB overrides
inherited automatic color. An explicit selector in the same style takes
precedence. Explicit false restores the bound RGB or the black default.

Horizontal LTR and RTL modes inherit and reset. `page` selects the supported
layout's LTR direction. Physical alignment stays physical and logical alignment
follows direction. Vertical/sideways writing, automatic direction and RTL layout
objects require loss permission.

Widow and orphan counts inherit independently. Both at two enable native widow
control. Both at zero or one disable it. Other pairs need loss permission and
keep the inherited flag.

Contextual spacing suppresses adjoining margins when both paragraphs enable it
and share a named style. Automatic styles compare by named parent. Local margins,
explicit resets, and automatic run and paragraph-mark formatting take precedence.
Conditional styles are unsupported.

Line height inherits as one of normal, proportional, fixed or minimum. A local
`fo:line-height` overrides minimum height and extra leading. Proportions round to
1/240 of a line and lengths to twips. Nonpositive or unrepresentable heights fail with `FormatLimit`. Font-independent spacing, pixels, standalone extra leading
and concurrent minimum/extra leading need loss permission. Writer can clamp
percentages below 50%.

Writer can size a blank paragraph or final empty line using paragraph defaults,
authored whitespace, break formatting or the paragraph mark. Word uses the
mark's metrics. A difference under font-dependent spacing requires loss
permission. The fallback keeps breaks, whitespace and mark formatting.

Hidden paragraph marks remain editable in Word. Joins with different paragraph
properties and joins across source sections require loss permission. Styled
trailing whitespace with different font metrics also requires loss permission
under font-dependent line spacing. The fallback retains the source formatting.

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

Native numbering supports nine levels, headers, multiple item paragraphs, nested
lists, starts, restarts and discontinuous continuation. Only the first direct
paragraph advances the counter. Sublists-only items keep implicit ancestor
counters. Explicit continuation references take precedence over the continuation
flag. Styles use named and automatic scopes, inherited levels and declaring-part
font aliases. Extra level definitions require loss permission and are omitted.
Active nesting beyond nine exceeds the native limit.

Word numbering names are limited to 253 UTF-16 code units. Longer source names
require loss permission and are shortened at a character boundary. List bindings,
counters and commas in names are preserved.

Labels include decimal, repeated Latin letters (a…z, aa, bb…), Roman, suppressed
labels and Unicode bullets. Modern label alignment preserves indents, margins,
tabs, separators and fonts. Legacy width-and-position lists use native Word
numbering for alignment and minimum distance. Physical alignment in a level
with mixed directions and first-line offsets combined with reserved label space
require loss permission. Counter or nesting overflow fails.

An empty label omits the separator and tab unless `NoNumberingShowFollowBy` is
enabled. Visible custom labels keep their separators.
`TabAtLeftIndentForParagraphsInList=true` allows a tab at the hanging indent
while retaining the authored list stop. In Word compatibility mode 15, a later
stop requires loss permission if the source skips the indent and Word uses it.
With the indent stop disabled, body tabs between an ordinary stop inside the
hanging indent and a later list stop also require loss permission. The fallback
retains the authored tabs.

Named `number:num-list-format` templates support literal and reordered or
repeated level placeholders. `style:num-list-format-name` overrides legacy
affixes and display level. Definitions resolve in their declaring part, then
common styles. References above the current level and suppressed counters contribute no
number. Literal-only labels survive. Numeric bullet placeholders and literal
percent-digit sequences require loss permission.

Producer `loext:num-list-format` overrides legacy affixes and uses
`%1%`–`%9%` markers. A suppressed current counter displays inferred outer
affixes. A suppressed ancestor removes literals through the next percent sign.
Unavailable levels remain literal with a warning. Trailing suppressed
references, simultaneous named/inline formats and inline bullet formats require
loss permission. Conflicts keep the named format or the bullet. Word can drop
repeated current-level placeholders when saving after renumbering.

A native list instance can use bound text for unavailable ancestor counters.
Its current counter stays live. Word can truncate patterns longer than 31 UTF-16
positions, counting each numeric placeholder once. It can display placeholders
after the ninth as literal text and drop a line feed inside a label. These
patterns require loss permission, and the DOCX retains the complete pattern.

Word keeps generated numeric labels together. `UnbreakableNumberings=false`
requires loss permission for bound labels that can break. The fallback keeps
editable numbering. An omitted setting uses ordinary native numbering. Writer
can still wrap labels when it opens the source without an explicit setting.

Affixed and supplementary-plane bullets use constant numbering templates.
Image labels, synchronized letters (aa, ab, …),
cross-level consecutive counters, per-item overrides, numbered paragraphs,
non-100% relative bullets and percent affixes require loss permission. These
fallbacks retain item text.

### Headings

Headings share the paragraph/list path and preserve actual outline levels 1–9 without invented
formatting. The document outline style controls labels/layout; heading style overrides share its
counters. With `UseOldNumbering=true`, a missing ancestor displays its start minus one and its
first actual heading uses the start. A Writer configuration group without the flag uses the same
policy. Otherwise missing ancestors consume their initial values. Higher headings reset lower
counters and suppression does not advance them. Enabled restarts use an explicit start or zero when absent;
an inactive start does not restart. Headings in ordinary lists use the list counters independently.
Paragraph default-outline metadata
is retained, while existing ordinary paragraphs explicitly suppress inherited outline assignment.
Outline definitions above level nine require diagnosed omission in lossy mode; active headings
above nine still fail rather than being lowered or dropped. Heading IDs/conditional styles and
broader reference behavior remain unsupported.

### Tables

Tables support grids up to 63 columns, ordered cells, rectangular horizontal
and vertical merges, repeats, nested tables and ordinary paragraph/list content.
Overlapping or out-of-grid merges and missing covered cells fail. Cell repeats
must be unmerged. Repeated rows cannot include vertical merges. Missing trailing
ordinary cells become empty cells. Repeated XML identities keep the first copy
with a warning.

Cell properties resolve through explicit cell parents, row default, column
default and family default, with explicit resets. Cell text precedes paragraph
and span overrides. Table names become captions. Table styles keep distinct
identities, while row, column and cell styles store resolved properties.

Supported layout includes physical widths, weighted columns with an absolute
table width, alignment, indent, height/minimum/splitting, contiguous initial
headers, fills, padding, basic borders and vertical alignment. Row sizing
inherits independently. The nearest height or minimum applies. Optimal rows
grow with content and retain inherited minima. Fixed heights round to at least
one twip. Heights are limited to 31,680 twips.

Collapsing borders select the wider shared edge by exact decimal lengths before
rounding. Explicit double-border components supply that total and map to
editable Word presets. Side declarations override the shorthand. The
converter maps stroke order to Word's physical coordinates independently
of which cell carries the edge. Unmatched components require loss permission
and use an equal double border. Pixel components require loss permission and
use the generic width.
Without explicit components, the generic width divides equally between the
two strokes and gap, within 0.25–12 pt per component. Excess comparison
precision fails. Word can draw competing partial borders as separate
strokes. The converter assigns one owner per shared edge and requires loss
permission where merged cells prevent that assignment. It retains source
borders on unresolved segments and still resolves independent edges.
Separating borders also require loss permission.

Table formulas and types, covered-cell content and styles, noncontiguous
headers and weights without a total width require diagnosed loss.

## Pictures, pages and stories

### Pictures

Manifest PNG, JPEG and SVG assets retain original bytes, including recognized
unreferenced entries. Package IRIs support escapes and ordinary dot segments.
Container integrity and SVG XML are validated without decoding images or
resolving SVG resources. The first supported frame alternative wins. A preferred
SVG uses Office 2019+ binding, with the first later PNG/JPEG as fallback if present.

Pictures support inline and paragraph/character/page anchors, fixed dimensions,
selected reference areas, alignment, offsets, square/top-bottom/run-through
wrapping, stacking order, mirrors,
metadata and whole-image links. Repeats get distinct IDs. A standalone
first-page frame before body blocks attaches to the first paragraph or a
one-twip carrier. Other standalone page frames require explicit page sequences.
Office 2019+ can display SVG without a matching raster fallback.

`ImagePreferredDPI` is a signed 32-bit setting for the physical size of newly
inserted Writer pictures. Zero and negative values use the default. Positive
values require loss permission. The fallback preserves existing pictures and
uses Word's normal insertion size.

| Picture effect | Supported subset |
| --- | --- |
| Baseline shift | Composes with the surrounding text shift within ±22 inches. |
| Opacity | 0–100% at 0.001% precision, inherited with resets, multiplying pixel alpha. |
| Raster color | Standard mode, 100% gamma, zero brightness, contrast and channel adjustments, and disabled inversion. Active color adjustments require loss permission. |
| Crop | Signed physical insets on PNG/JPEG with density and without EXIF. Native values round to 0.001% of image size. `auto` resets. No visible area fails. SVG, missing density or EXIF require crop omission with loss permission. |
| Transform | Ordered translation and rotation for fixed-size, run-through, page-offset pictures. Other anchors, group members, scale and shear require loss permission. |
| Shadow | Inherited `draw:shadow` visibility, RGB, opacity and signed offsets. Visible shadows require color and both offsets. Inline flow reserves geometric extents at nonzero image and shadow opacity. Blur and `style:shadow` are unsupported. |
| Wrap contour | Floating fixed-size raster pictures retain one polygon or straight-edged path within the original image, with outside or full wrapping and the authored wrap side. A path can close implicitly. Pixel coordinates follow the original bitmap. Physical values require encoded density. Crop, mirrors, contour recreation, curves, multiple rings and unsupported placements require loss permission. |
| Contour paint | The same outline clips image paint by default. Writer’s `NoClippingWithWrapPolygon=true` keeps the full bitmap visible. Word stores the paint outline and wrap points separately. |

External, base64 and other media, picture text, frame objects, conditional
mirrors and dynamic wrap require loss permission. Missing frame dimensions
use diagnosed intrinsic-size/aspect fallback from PNG/JFIF density or 96 dpi.
SVG-only frames without dimensions require omission. Missing package members
and malformed containers fail. EXIF orientation and color management remain
outside the profile.

### Shapes and text frames

Rectangles, circular rounded corners, full circles and ellipses, and straight lines remain editable
in Word 2010 and later. Nested groups retain member order, geometry, names, alternative text and
embedded pictures. Shapes share picture anchors and wrapping. Labels retain editable paragraphs,
supported styles, spans, links, spaces, tabs and line breaks. Solid fills and strokes, opacity,
line width, and supported shadows and text insets survive.
Enhanced rectangles with full rectangular paths, full text areas and standard
connection sites also remain editable. This includes Writer's literal view-box
rectangles and imported rectangles built from width and height guides.

Empty or collapsed groups, independent child anchors, group style effects, transformed shapes
and other contours require loss permission.

Drawing groups preserve straight connectors, orthogonal routes of up to five segments,
and open routes of one to four cubic segments that fit a curved DrawingML preset. Cubic control
points match within 0.02 mm per axis.
Endpoints can attach to matching side midpoints on ordinary rectangles in the same group.
An explicit side can differ from its saved point by up to two twips per axis to account for
Writer rounding. Inferred sides require a unique match within 0.01 mm per axis. The saved
route stays at its authored coordinates.
Word reroutes after edits. Explicit routing distances and unresolved attachments require loss
permission and keep the saved route. With loss permission, a single open cubic path outside
the presets stays editable as a freeform without connector routing or endpoint attachments.
Standalone connectors need loss permission. Straight endpoints and single open paths retain
their geometry as a line or freeform under the same anchors as other shapes. Inline Writer
paths with omitted start coordinates use the saved baseline position when the path agrees
with the end displacement. The fallback loses routing and attachments. Unsupported routes
are omitted with a warning.
Two standard sites on sibling rectangles can establish a common translation for a saved path
with free-floating, fixed paragraph offsets. On single-column pages with fixed margins,
square-wrapped paths can retain horizontal overhangs outside the native wrap box.
Tested Writer DOCX imports lose the live attachments.

Editable text frames support fixed width, fixed or content-sized height, and inline or floating
placement. Word can also fit unbounded, nonwrapping body text frames to their text width. The result uses
Word's available width and font metrics. Frame stories keep supported paragraphs, lists, tables
and links. Authored inline pictures stay editable. With loss permission, directly attached
pictures in a fixed run-through frame can retain their offsets. Alignment can use the frame,
its content area or its horizontal margins when the required insets are known. A frame and
picture on the same side of body text use an editable group with Word's resizing and stacking behavior.
Different layers use separate anchors when the paragraph-anchored frame has explicit
offsets. Moving the frame leaves those pictures in place. Other floating pictures require
loss permission and become inline. A standalone picture occupies its own paragraph.
Solid backgrounds, uniform borders and padding survive. Fixed frames can join groups.
Keeping an authored fixed width with nonwrapping text requires loss permission and uses wrapping.
Width bounds, tables or manual line breaks in automatic-width frames, and Writer's `FrameAutowidthWithMorePara`
editing rule require loss permission. The fallback keeps the editable frame and its contents.
For the Writer rule, a frame that already contains multiple paragraphs uses its container width.
Auto-height frames carry a positive initial extent so Word can lay out text and padding.
Height caps and positive minimum heights require loss permission. A minimum only seeds the height.
Named floating frames with fixed dimensions can share an editable chain within the body or within
one header or footer. Continuations may contain an empty paragraph as a placeholder. Unmapped
chains retain their frame stories independently in lossy mode. Repeated frames retain a link on
the first expanded copy. Nested text boxes require loss permission.

### Equations

Inline formula objects use editable Word math. The converter reads inline MathML or a
manifest-declared formula directory linked from the frame. It preserves identifiers, numbers,
fixed operators, text, rows, fractions, roots, scripts and common fixed or stretchy delimiters. Supported token
styles are normal, italic, bold and bold italic. Writer's StarMath annotation is accepted
when the supported authoring notation agrees with the presentation expression.
MathML `mstyle` scopes these variants. Verified StarMath `bold`, `nbold`, `italic`
and `nitalic` change the authored weight or slant independently within their operands.
Sans-serif and monospace MathML variants use native math alphabets or editable text runs
where the alphabet lacks the requested form. Verified StarMath `font serif`, `font sans`
and `font fixed` scope the family of identifiers, numbers, function names and quoted text.
Greek symbols and operators retain native math styling. Formula settings supply configured
font names when available. The standard Liberation families use Times New Roman, Arial and
Courier New respectively. Other configured names are retained, subject to font availability
in the editor.
MathML foreground color and verified StarMath color commands apply to editable tokens
and native marks such as fraction rules, radicals and delimiters. StarMath RGBA retains
the authored transparency. Independently colored delimiter marks require loss permission
and remain editable as literal operators.
MathML point and percentage sizes and verified StarMath `size` scopes use native half-point sizes.
Editable fractions and scripts retain explicit operand sizes. Verified relative StarMath sizes use
the embedded base and script sizes when declared, with Writer defaults otherwise.
Verified notation includes quoted text with escaped quotes, decimal and scientific numbers, infinity, Greek names,
unary signs, square and indexed roots, Latin trigonometric, exponential and logarithmic
keywords, and explicit `func` names with verified spelling. Juxtaposed operands retain their grouping,
including a function term followed by a differential.
Right-side scripts accept either source order and the `rsub`/`rsup` and `sub`/`sup` aliases.
One script pair per side and ordinary centered scripts remain editable, including
mixed placements and a missing slot on either side. Operator limits keep their
existing placement rules.
`mfenced` and expanded operator rows support paired or one-sided fences and uniform
separators, including verified StarMath `mline`. Mixed separators remain editable
literal tokens with a diagnostic.
Fixed and growing edges keep their sizes independently, including nested pairs.
Fractions keep their bar, zero thickness or bevel. Custom thickness or argument alignment
requires loss permission. Verified StarMath `over`, `frac` and `wideslash` keep their
operand grouping, and `binom` keeps its two editable stacked rows.
Verified StarMath `/` and `slash` use editable linear fractions. Multiplication,
division, and fixed reverse slashes retain their glyphs and grouping. `widebslash`
requires loss permission and keeps both operands with a fixed reverse slash.
MathML `mphantom` and verified StarMath `phantom` keep the hidden expression editable
and reserve its space in the equation.

MathML tables become editable matrices. Short rows pad with empty cells. Matrix
columns preserve consistent alignment from table, row and cell declarations.
Conflicting alignment uses the table default with a diagnostic. A verified StarMath
stack becomes a Word equation array. Stack alignment overrides require loss permission,
as do spanning cells and labeled rows.
StarMath `newline` keeps each authored line, including blank lines. Centered lines use
an equation array. Uniform left or right alignment uses a single-column matrix.

Explicit fixed hats, dots and tildes, stretched vector arrows, and spanning overlines
and underlines stay editable. Stretched hats and fixed-width vector arrows require
loss permission. Word limits the width of the hat and stretches the vector arrow.
Stretching overbraces and underbraces use native Word grouping characters.
Their annotations use editable upper and lower limits. The StarMath verifier
checks the brace direction and the scope of both operands.

Grouped sums, products and integrals retain their editable operands and bounds.
Word uses n-ary operators for side bounds and editable limit elements for bounds
above and below an inline operator. Mixed bounds keep their individual positions.
The named limits `lim`, `liminf` and `limsup` keep their lower bounds
and grouped operands. Writer's `from` and `to` bounds retain their vertical placement.

Fixed dimensions, custom offsets, floating placement, other stretching, and formula-specific formatting
without a native mapping require loss permission. Supported expressions then use Word's
inline layout. Unverified StarMath source and unsupported MathML structures omit the
editable equation, with any supported frame preview available as a fallback. Object
settings and display behavior outside this profile remain diagnostic.

### Pages and sections

Page sections map dimensions, margins, orientation, vertical alignment and supported page
counter formats. An explicit default page layout supplies default properties. Writer's built-in
`Standard` master supplies the initial page layout and header/footer variants when present.
The last definition with that effective name applies. A nonempty `style:display-name` takes
precedence over `style:name` for this selection. Paragraph/table master assignments start pages,
even for the same master, and an assignment on the first block takes precedence. Assignments
inside cells are ignored as ODF requires. Restarts occur only at page starts. Inherited auto clears
break/restart controls. Ordinary paragraph page breaks keep the current section. Master assignments,
geometry changes, page-number resets and table boundaries retain section handling.
After the first block, a numbered restart with a master uses a native odd- or even-page section.
Word inserts any required parity page as the document flows. Shared headers and footers remain
shared, and the margin policy follows the source layout.
Horizontal Writer line-only grids with Word-compatible metrics and explicit base and
zero ruby heights become editable section grids. Paragraph snap settings inherit and
can be reset. Explicitly disabled layouts clear inherited grids and omit validated cached
dimensions, colors and flags. Centered grids, reserved ruby baselines, and visible or printed rules
require loss permission. On snapped body paragraphs, exact spacing, proportional
spacing other than 100%, and minimum spacing above the grid pitch also require it.
Lossy conversion retains the physical margins, authored spacing and any representable
pitch. An explicit `MsWordCompGridMetrics=false` also requires loss permission because
it changes CJK line metrics outside the grid.
With Writer's `TreatSingleColumnBreakAsPageBreak=true`, a column break before a later
single-column body paragraph starts a page and stays editable as a column break. Dormant
initial and break-after controls require loss permission. With `false`, loss permission
keeps current single-column flow and omits its dormant breaks. Supported multi-column
paragraph breaks stay native.
An explicit `text:page-sequence` retains each declared page, its master and its page-anchored
drawings. Blank pages survive. Drawings follow their physical page numbers and retain source
order within each page. Named text frames can link across these pages. Unsupported drawings or
anchors require loss permission. The sequence cannot be mixed with flowing body blocks.
Mirrored page layouts swap the physical left/right margins on even pages, including declared
gutters. Only selected body layouts choose the native document-wide policy. Mixing mirrored and
ordinary layouts requires loss permission and retains the first selected policy.
Mirroring cannot combine with a native top-gutter policy. Lossy conversion retains physical body
margins by folding top gutters into the top margin, with an explicit loss diagnostic.
Dimensions fit the 22-inch/twip limits. Native column counts are at most 32,767; Word's editor
supports at most 45. Unequal columns include the [explicit count Word requires](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/ef7027d4-e05d-473b-8777-dcc2aee91935).

ODF 1.4 `style:margin-gutter` and the legacy `loext:margin-gutter` are included in stored physical
margins. Native base margins subtract that width, preserving the body area and text columns.
Page defaults inherit independently; zero clears the gutter. Page writing direction selects the
side; `GutterAtTop` takes precedence. Unsupported page text flow still requires loss permission.
The nonnegative width must fit the physical binding margin and the native 22-inch range.
Weighted column ratios compile to fixed native widths; later margin/gutter edits can resize
them differently from the source.

Named sections retain bookmark ranges and region links. Equal columns/gaps or positive weighted
columns/adjacent indents become sequential native sections. Nested unstyled sections use one column
and restore enclosing columns on exit. Continuous/page boundaries attach to existing paragraphs;
after a table, a one-twip carrier is needed. Final columns can restore without another paragraph.
Source nesting and future style-driven layout edits are not reconstructed.

Password-free body-section protection retains locked and editable ranges across paragraphs,
lists, tables and supported column boundaries. Each section's declared/default policy applies to
its own region, including nested exceptions; adjacent locked regions keep distinct boundaries.
A terminal locked region stays locked through the document end. Password keys, empty policy ranges
and protection in cells or secondary/history stories require diagnosed loss. Nested regions can
split a containing range into multiple native sections; unlocking those fragments is not atomic.

Page borders and padding contribute their full widths to the body margins.
Solid, dashed, dotted and supported double strokes remain editable.
Word uses one offset origin for the entire border. Text-relative distances
use padding. Page-relative distances use physical margins. Distances that
cannot share one exact native origin require loss permission. The fallback
keeps the authored body insets and approximates border distances. Unequal
horizontal insets also require loss permission with mirrored margins.
Equal black lower-right shadows remain editable when the authored offsets and the
right and bottom border widths are within half a twip of those native stroke widths.
Other shadows require loss permission. A single
unblurred physical shadow preserves its body insets even when the paint is omitted.

Active column separators require loss permission. The editable Word fallback is a
solid black rule centered between occupied columns. Stroke width, pattern, position
and extent can differ, especially for page layouts and asymmetric column indents.
Disabled and zero-size separators stay off. At a separator-only change coinciding
with a column break, the break takes precedence.

Pages with one opaque, full-page background use Word's editable page color. Writer layout
fills and automatic drawing-page styles linked from a master are supported. A linked fill
takes precedence, and conflicting local colors require loss permission. Legacy `transparent`,
drawing `none`, and an empty background-image without local fill clear inherited color.
LibreOffice documents and documents declaring Writer's `PrintPageBackground` can use
default paragraph shading as fallback page color.
An explicit zero-opacity fill leaves the page clear.
Lossy conversion makes translucent colors opaque, clears fully transparent fills, and omits
mixed colors and fills clipped to page borders. Linked styles outside the automatic scope,
background images with content, and other unqualified fills require loss permission.
`PrintPageBackground` is inactive without source page paint. With paint, its document-level
policy requires loss permission and Word uses its application print preference.

Automatic different-master changes, side-only pages,
outer indents, unbalanced columns and conditional/hidden/linked section behavior require
loss permission. Cached section text survives; external sections are never fetched. Cell column/
page changes and incompatible boundary combinations require loss. Negative margins become zero with
warnings; invalid/cyclic/missing references and unrepresentable geometry remain errors.

### Headers and footers

Native headers/footers keep ordinary/left/first variants and story-local image/link relationships.
Missing variants fall back to ordinary; absent/disabled definitions clear previous-section inheritance.
Disabled cached content remains in unused parts. First-page activation follows master changes;
continuous column sections inherit prior stories. Content reuses paragraphs, lists, tables,
pictures, headings and navigation with declaring-part styles and separate heading counters.

Fixed/minimum story heights, body gaps, indents and dynamic spacing use margins/borderless table
containers and explicit one-twip carriers. This adds native structure, not the ODF editing model.
Nonzero outer margins, borders/backgrounds/padding, page/column controls, notes and variable updates
in stories require loss permission. Automatic next-master changes selecting different stories are
unsupported. Extents/minima must leave positive content/body height.

### Footnotes and endnotes

Body footnotes/endnotes become native references and separate parts using the ordinary content
path. Custom marks, supported numbering formats, starts, continuous numbering and footnote page
restarts survive. `text:citation-body-style-name` styles the reference in the document;
`text:citation-style-name` styles the citation inside the note. Existing note paragraphs use their
own styles and ordinary inheritance. `text:default-style-name` is an insertion default and does
not restyle them; the association for creating new notes is not mapped.
Custom marks do not advance automatic counters.
Defaults are decimal footnotes/lower-Roman endnotes starting at one; placement is page-bottom/
document-end. Each repeated note gets a new native body/ID. Cross-story links remain possible.
For files whose `meta:generator` identifies LibreOffice, an explicit note start is a zero-based
offset. Writer footnotes that restart on each page begin at one and discard the inactive offset.
Other ODF inputs use the declared first number directly.
Writer's automatic hanging note-number gap requires loss permission where it
can affect the marker or first line. The fallback keeps the native note,
indentation and authored whitespace. `NoGapAfterNoteNumber=true` uses ordinary
native note spacing.
On single-column pages with multicolumn sections, Writer's `FootnoteInColumnToPageEnd`
places existing footnotes across the page. The DOCX uses a single footnote column in
each section and Word compatibility mode 15. Loss permission is required when the
document also has multicolumn pages, positive hyphenation zones, disabled external
leading or enabled page-start spacing.
Section/chapter configuration, note masters, affixes, synchronized letters and continuation notices
need diagnosed fallback; nested notes and notes in headers/footers are unsupported.
Inline pictures survive in both note types. Floating pictures require loss permission and become
inline. Note shapes, groups and text frames require loss permission. The fallback retains their
label text as ordinary note text and omits the drawing and its formatting.

Complete page-layout footnote separators retain solid/disabled paint, RGB color, thickness,
alignment, before/after spacing and body-relative width from 0 to 100% in 0.1% increments.
The native rule also applies to continued notes and survives without existing note bodies.
The first selected body layout chooses this document-wide policy; differing selected policies
require diagnosed loss. Patterned lines, incomplete declarations and finer/out-of-range percentages
need fallback. Zero maximum footnote-area height means unbounded; finite caps are unsupported.
Word draws a hairline at zero width. LibreOffice misimports these native rules.

## Comments

Main-story annotations become native point or range comments, including ranges across paragraphs
and tables. Each repeated occurrence gets its own body and ID. Bodies use the ordinary text/list
writer, retaining supported spans, links, bookmarks, fields and PNG/JPEG/SVG pictures. Author, initials
and typed date remain authored values. Character styles are resolved to direct formatting in
comments; subsequent edits to those native styles do not restyle the comment text. Absent
attribution stays empty/absent. The Word-compatible profile bounds authors to 255 UTF-16 units,
initials to nine and dates to four-digit positive years;
excess values fail without truncation. End-of-day hour 24 maps to the equivalent next-day midnight;
date offsets/fractions are retained, without timezone guesses
or a promise that editors display them identically.

Named range pairs must be unique; point names need not be. An unmatched end is ignored under ODF
rules. Ranges crossing independent stories are invalid. Repeats crossing a range boundary require
diagnosed fallback: extra starts become points and extra ends are omitted. Comments in notes,
headers/footers or other comments, block content beyond paragraphs/lists, box geometry, initially
open boxes and authored date display captions require diagnosed omission.

## Tracked changes

Insertions and paragraph-based deletions in the main story and note bodies retain authored
creator/date attribution and editable native revisions. Paragraph marks preserve current joins and
restored breaks, including whole paragraphs and repeated cells. Deleted text remains inactive;
supported spans, links, fields and PNG/JPEG/SVG pictures survive. Attribution follows
the [comment metadata limits](#comments).

One source change can produce several native records for runs and paragraph marks; editing them
individually does not preserve the source change as one atomic operation. The authored
`text:track-changes` flag controls future edits, independently of existing history; its ODF default
is true. Change marks without declarations in their enclosing text scope are ignored under ODF rules.
Editors may add their required caret paragraph when the entire current story is empty.
Writer's empty `RedlineProtectionKey` uses the native default of unlocked change tracking.
A nonempty key enables recording even when `text:track-changes` is absent or false. Strict
conversion rejects the key. Lossy conversion keeps recording enabled and warns that the lock was omitted.

`ShowRedlineChanges` leaves text and attribution available for accept/reject operations and
controls only revision markup. The default is shown.

Writer character-format changes with a prior text style use native run-property revisions.
Word can accept the current formatting or restore the complete prior run properties.
Each retained range stays within one ordinary paragraph. Unsupported formatting history, comments on
changes, tracking in comments/header/footer scopes, mixed or overlapping histories and
structural changes require diagnosed fallback. Deleted bookmark, note and variable bindings
require omission. Ranges must balance within an independent story. Ranges crossing repeats,
overlapping paragraph-mark attributions and empty or unattached definitions require fallback.

## Fields, properties and indexes

Fields retain authored caches independently of live instructions. Live fields request reader
recalculation. Fixed fields keep native locks where mapped. Malformed flags or typed values
and nested markup in character-only fields fail.

| Source field | Native mapping and limits |
| --- | --- |
| Page number/count | PAGE/NUMPAGES with supported numbering switches; adjusted/adjacent-page selection falls back to diagnosed cache |
| Bookmark/note reference | REF/PAGEREF/NOTEREF for text/citation, page or direction; forward targets resolve; unsupported formats/missing targets keep diagnosed caches |
| Date/time | DATE/TIME with scoped Gregorian pictures, language and field color; fixed/live caches remain independent of optional typed values |
| Metadata | Native built-in or DOCPROPERTY fields with fixed/live state and independent caches |
| Simple string variable | Each main-body assignment gets SET; displays/getters use REF bound to the last preceding assignment |
| Static string user variable | Native docVars and DOCVARIABLE, including getters across stories |
| Basic sequence | SEQ increment/repeat/nonnegative reset and Arabic/Roman/Latin formats; named value/page/direction references use bookmarks and REF/PAGEREF |

Page/reference fields work in body, spans, links, lists, cells, stories and notes. Referenced repeated
identities need diagnosed first-copy resolution. Temporal styles support two/four-digit years,
numeric/textual months, days/weekdays, hours/minutes/whole seconds and AM/PM. Picture literals and
field arguments keep distinct escaping. Nonzero adjustments, alternate calendars, elapsed/fractional
seconds, automatic ordering, conditional styles and apostrophes in picture literals require cached
fallback. Typed temporal values retain XML lexical validation without spreadsheet year/serial bounds;
they are not stored as a second hidden native value.

Optional `meta.xml` follows the shared [document-property mappings and limits](properties.md).
Bound fields retain their independent cached display; property preservation does not recalculate it.

Simple variables recognize literal strings; sequences recognize basic expressions in known
ODF/OpenOffice namespaces. Numeric/date/time/computed variables, chapter-dependent sequences,
caption/chapter projections and interactive input require cached fallback. Updates outside the
main body or in omitted structures invalidate affected live definitions. Simple getters outside
the body or before an assignment also need fallback. Missing/duplicate declarations and type
conflicts fail. Editing a SET updates bound REF values; inserting a new SET does not rebuild the
source assignment graph. Source caches, hidden setters and case-safe aliases remain independent.

Document-wide heading-based tables of contents become complex TOC fields with outline bounds,
applied-outline selection and hyperlinks. A document-wide index driven solely by named paragraph
styles uses a Word style-selection field with comma-separated names and levels. It includes
the automatic styles and contextual variants of each selected style. Word regeneration depends
on its field list separator. Style classes, mixed heading/style selection, ambiguous style names,
levels outside the contents depth or Word's nine levels, and selected styles in secondary stories
require loss permission. Selecting `Normal` also requires loss permission because Word includes
unstyled paragraphs. The name-and-level list must fit Word's 255-character field argument.
Marks, chapter scope and explicit entry templates also require loss permission.

Titles stay outside the field. The converter keeps exact saved text, tabs, formatting, links and
nested fields, including stale entries. Fields start unlocked and clean. Empty saved bodies use a
one-twip field carrier. For unsupported generation rules, lossy conversion keeps the supported
saved content as ordinary document content. Other index families, nested/story/cell indexes and
non-paragraph caches are outside generation support. Index protection follows section protection.

## Loss policy and working set

Strict mode fails on unsupported content. `AllowLossy` permits diagnosed omissions.
**Unknown blocks and inline elements can lose their entire subtree, including cached text.**
Known character-only author, sender, file, template, sheet, chapter, page-continuation and
database fields retain literal cached text and formatting with a warning. Their fixed flags
and character-only content still need to be valid.

Other embedded objects, live user-context and database fields, and general
computed dataflow remain unsupported.

The shared [memory contract](memory.md#what-the-library-admits) describes admitted working sets,
streaming paragraphs/stories and repeated-table storage.

See [delivery checks](qualification.md), [reference policy](conversion-baseline.md) and the source
checkout’s fixture evidence at `tests/fixtures/features/README.md`. Native schema/content checks do not
establish universal editor behavior, reference package equality or pixel parity.
