# Text-document conversion: ODT → DOCX

See the [usage example](../README.md#use-the-library) and
[stream and memory contract](memory.md) for `TextDocumentConverter.ConvertAsync`.

ODT input uses ODF 1.2–1.4 ZIP32 with matching mimetype and manifest identities.
The reader checks XML, paths and CRCs. Encryption and ZIP64 fail. Empty script and event
registries are accepted. Script code, event bindings and unknown registry content require loss
permission and are omitted.

## Document settings

`settings.xml` accepts XML whitespace. Malformed or duplicate values fail. Flags use Booleans,
`PrinterIndependentLayout` uses a string, and `CharacterCompressionType` uses a short. Revision
IDs are signed 32-bit values sorted as unsigned.

### Editing, view and saved state

| Setting | DOCX behavior |
| --- | --- |
| `InBrowseMode` | Web or print view |
| `ShowRedlineChanges` | Revision markup visibility, independent of recording and comments |
| `LoadReadonly` | Recommends read-only opening when true. |
| `ProtectForm` | Enforces form and body-section protection and leaves unprotected sections editable. Disabling enforcement for protected sections requires loss permission. |
| `ProtectBookmarks`, `ProtectFields` | `false` uses native defaults. `true` requires loss permission. |
| `EmbedFonts`, `EmbedSystemFonts` | Retain separate preferences for embedding fonts and including system fonts. |
| `EmbedOnlyUsedFonts`, `EmbedLatinScriptFonts`, `EmbedAsianScriptFonts`, `EmbedComplexScriptFonts` | Accept unrestricted embedding (`false`, `true`, `true`, `true`). Other selections require loss permission. Embedded font assets follow the [font profile](#text-styles-and-navigation). |
| `RsidRoot`, `Rsid` | Keep root and session IDs. Zero IDs, sessions before the root and Writer-specific run or paragraph markers require loss permission. |
| View area | Four signed 64-bit zeros use the native default. Nonzero or incomplete rectangles require loss permission. |
| `IsLabelDocument` | `false` uses ordinary editing. Synchronized labels require loss permission. |
| `SaveGlobalDocumentLinks` | Inactive in ordinary ODT. Enabled `text:global` requires loss permission. Master-document packages are unsupported. |
| Database settings | Empty names, empty commands and command type zero use native defaults. Other values require loss permission. Without database display fields, `EmptyDbFieldHidesPara` is inactive. Lossy conversion keeps field caches and paragraphs. |

### Typography, paragraphs and tables

| Setting | DOCX behavior | Cases requiring loss permission |
| --- | --- | --- |
| `AddExternalLeading`, `UnxForceZeroExtLeading` | `AddExternalLeading` inverts `noLeading`. | `UnxForceZeroExtLeading=true` with active external leading. |
| `MsWordUlTrailSpace`, `MsWordCompTrailingBlanks` | Set trailing-space underlining and retain native alignment and underlining, respectively. | `MsWordCompTrailingBlanks=false`. |
| `DoNotJustifyLinesWithManualBreak` | Suppresses justification at manual line breaks. |  |
| `JustifyLinesWithShrinking` | `true` uses mode 15 for justified paragraphs and styles. `false` uses legacy justification. | Conflicting layout modes. Authored alignment survives. |
| `UseVariableWidthNBSP` | Keeps Word's fixed-width nonbreaking spaces. | `true`. |
| `IsKernAsianPunctuation`, `CharacterCompressionType` | Punctuation kerning needs run kerning. Separate compression modes are `0` (none), `1` (punctuation) and `2` (punctuation and Japanese kana). Pinned Writer ignores both DOCX controls. |  |
| `BalanceSpacesAndIdeographicSpaces` | Balances half-width and full-width spaces. |  |
| `AddParaTableSpacing` | `true` sums adjoining margins. Otherwise Word takes the larger margin. |  |
| `HeaderSpacingBelowLastPara` | On the final non-table paragraph of an active header or footer, false or omission suppresses after-spacing. True keeps the margin plus proportional leading above 100%. Direct paragraph overrides preserve named style margins. | Unresolved or unrepresentable leading. |
| `AddParaTableSpacingAtStart`, `AddParaSpacingToTableCells`, `AddParaLineSpacingToTableCells` | `true` keeps native spacing at supported page, column and story starts (first flag) or cell bottoms (other flags). | `false`. |
| `UseFormerLineSpacing`, `PropLineSpacingShrinksFirstLine` | `false` and `true`, respectively, use native proportional spacing. | Opposite values. |
| `IgnoreTabsAndBlanksForLineCalculation` | Inactive with uniform Latin metrics in ordinary text or without affected whitespace. Authored breaks separate checks. | Affected inline objects or opaque content. Whitespace and formatting stay editable. |
| `IgnoreHiddenCharsForLineCalculation` | `true` uses native hidden text on ordinary mixed lines. Either value works if hidden metrics fit the visible line or match a blank line. | Other metrics or fully hidden paragraphs. |
| `TabsRelativeToIndent`, `AlignTabStopPosition` | The first supplies a legacy custom tab origin if the ODF paragraph default omits it. The second uses Word's tab layout in centered or right-aligned paragraphs when `true`. | `AlignTabStopPosition=false`. |
| `IgnoreFirstLineIndentInNumbering` | `true` ignores first-line offsets on numbered lines. Writer defaults to true when its configuration omits this flag and `ConsiderTextWrapOnObjPos`. |  |
| `ApplyParagraphMarkFormatToNumbering`, `DoNotResetParaAttrsForNumFont` | `true` on the first flag lets paragraph marks format numbering. `false` on the second uses native label formatting. | Mark conflicts with the first flag off, or paragraph-decoration inheritance. |
| `ListLabelAlignmentIgnoresDirection` | `false` mirrors alignment with direction. `true` or omission from recognized older producer configurations keeps physical alignment. | Mixed directions within one level. The editable list uses relative alignment. |
| `MinRowHeightInclBorder` | Automatic rows ignore the flag. `true` uses native fixed or minimum sizing with supported borders. | Affected `false` rows or incompatible adjacent borders. Native sizing keeps heights, padding and borders editable. |
| `AdjustTableLineHeightsToGridHeight` | Snaps table line heights to the document grid. |  |
| `CollapseEmptyCellPara` | `true` uses native collapse for an empty trailing cell paragraph after nested content. | `false`. |
| `TableRowKeep` | `true` uses native row keeps in ordinary body tables. | First-paragraph keeps in the first cell with `false`, nested tables, cell sections or secondary stories. Paragraph keeps survive. |
| `InvertBorderSpacing` | False or omission adds side borders, padding and supported shadows to paragraph indents. True keeps authored indents. Cell borders are independent. |  |
| `DropCapPunctuation` | Inactive without drop caps. | Drop caps. Paragraph text survives. |
| `UseOldPrinterMetrics`, `OutlineLevelYieldsNumbering` | Accept either Boolean. Pinned Writer ignores both flags. |  |

### Printing and refresh

| Setting | DOCX behavior | Cases requiring loss permission |
| --- | --- | --- |
| `GutterAtTop` | Moves gutters to the top. Omitted widths stay zero. |  |
| `PrinterIndependentLayout` | `disabled` uses printer metrics. `high-resolution` uses device-independent layout. | `low-resolution` uses device independence and warns about virtual-printer resolution. |
| Printer defaults | Empty `PrinterName`, `PrinterSetup` and `PrintFaxName`. Enabled `AllowPrintJobCancel`, `PrintTables`, `PrintLeftPages` and `PrintRightPages`. Disabled `PrinterPaperFromSetup`, `PrintPaperFromSetup`, `PrintReversed`, `PrintProspect` and `PrintProspectRTL`. | Other values. |
| `PrintDrawings`, `PrintGraphics` | The later alias wins. `true` uses native printing preferences. | `false` keeps objects editable. |
| `PrintAnnotationMode` | Modes 0–3 are inactive without source comments. | Other short values or source comments. Word applies its markup preferences and keeps supported comments editable. |
| `PrintHiddenText` | `false` uses Word's default. Supported hidden content stays editable. | `true` with hidden-text styles or fields. |
| `PrintEmptyPages` | `true` uses native printing, including authored blanks. | `false` with blank-inserting numbering restarts or left/right-only layouts. |
| `PrintBlackFonts`, `PrintControls`, `PrintTextPlaceholder` | Defaults are `false`, `true`, `false`, respectively. | Forced black printing, form controls and placeholders. Opposite control or placeholder flags need permission when their content occurs. |
| `ContinuousEndnotes` | `true` uses native continuous flow. | `false` with endnotes. Notes stay editable in native flow. |
| `FieldAutoUpdate` | [Field refresh](#fields-properties-and-indexes) | |
| `ChartAutoUpdate`, `LinkUpdateMode` | Chart refresh needs charts. Link modes 0–3 are accepted. Pinned Writer imports link policy from its profile. | Writer charts or linked sections. Supported previews and section caches survive. |

### Drawing layout

| Setting | DOCX behavior | Cases requiring loss permission |
| --- | --- | --- |
| Floating frames | Legacy modes shift the anchor origin. Mode 15 keeps it. | Offset mismatches, negative paragraph-relative offsets on wrapped drawings in mode 15, and vertical-offset conflicts beside wrapped frames or tables. |
| `UseFormerObjectPositioning` | `false` uses modern spacing. Writer configurations default to legacy positioning. | Legacy positioning for floating drawings measured from paragraph tops or middles. |
| `ConsiderTextWrapOnObjPos` | Inactive for inline or unbounded wrap-through placement. In top-level body tables, flow-constrained paragraph-relative drawings use native placement with the flag off or with wrap-through. | Combinations beyond the cell alignment rule below. |
| `ForceTopAlignmentInCellWithFloatingAnchor` | With wrap influence, mode 14 keeps alignment for confined paragraph-relative drawings in aligned body cells with square wrapping or, when `true`, wrap-through. | Outside overlaps, incompatible combinations and mode 15 conflicts. Authored cell alignment remains. |
| `UseFormerTextWrapping`, `SurroundTextWrapSmall` | `SurroundTextWrapSmall` applies only to floating dynamic wrap. `style:wrap-dynamic-threshold` takes a non-negative length where `style:wrap="dynamic"` is declared. | For `UseFormerTextWrapping=true`, floating drawings with text wrap use native wrapping. Floating dynamic wrap uses two-sided square wrapping. See [picture wrapping](#pictures). |
| `MsWordCompMinLineHeightByFly` | Inactive without inline drawings. Element anchors override graphic styles. | Possible inline drawings use native line height. |
| `ClipAsCharacterAnchoredWriterFlyFrames`, `ClippedPictures` | Inactive picture clipping for supported still images and inline pictures, with native image dimensions retained. | Enabled clipping with possible inline frames keeps authored widths. Possible floating animations or placeholders. |
| `DoNotCaptureDrawObjsOnPage` | Inactive for inline and page anchors. Omission enables page capture with declared `ConsiderTextWrapOnObjPos` or LibreOffice files without configuration. Other Writer configurations default to unbounded placement. | Capture after edits, unconstrained character-relative origins, flow-constrained page positions and unbounded mode 15 cell anchors. |
| `DisableOffPagePositioning` | `true` preserves free wrap-through body offsets even with page capture. Other wraps follow their capture policy. | Unqualified story anchors, flow constraints, unconstrained character origins and unbounded mode 15 cell anchors. |
| `BackgroundParaOverDrawings` | `true` matches Word's paragraph and cell shading over behind-text drawings. | False or omitted when both occur. Table or row fills supplied to cells over these drawings. |
| `SubtractFlysAnchoredAtFlys`, `PaintHellOverHeaderFooter` | Lossy conversion keeps content editable with Word paint order. | Declared clipping on floating frames or frames outside ordinary inline body content. Behind-text body drawings with populated active headers or footers on either paint setting. |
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
  at use sites. Labels need a bound foreground. Opaque automatic text without
  outlines adapts to its background in Writer and Word. Editors can ignore
  partial opacity, freeze automatic fills on export or reset opacity on color edits.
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
their declaring part. Font aliases fall back from content.xml to styles.xml.
Missing references, duplicates and inheritance cycles fail.

Named paragraph next styles allow forward references, cycles and self-links. Omitted
links continue the same style. Automatic paragraphs use their common parent's link.
Explicit automatic or nonparagraph links require loss permission. Named paragraphs
keep parent links and inherited vertical margins, subject to explicit resets and
local automatic margins. Most other properties resolve during conversion.

Word style names use 1–253 UTF-16 units and exclude surrounding whitespace, tabs,
carriage returns and ASCII commas. Invalid names and exact duplicate named paragraph
labels require loss permission. The matching source key or first declaration keeps
the label. Generated names respect those limits and preserve bindings. Table
captions keep authored names.

Word uses native identities for Writer's canonical `Heading`, `List`, `Caption`
and `Index` classes. Qualified `Text body` based on `Standard` maps to `Body Text`
in paragraphs, next-style links and named TOC selections. Name conflicts, contextual
spacing, automatic child styles and ambiguous declaration order require loss permission.
Empty canonical `Standard` maps to Word's `Normal` with qualified default geometry
and no competing style name or TOC. A zero-margin paragraph default can set 100%
line spacing, inherited by ordinary body paragraphs bound directly to `Normal`.

With loss permission, Writer 26.8 documents with explicit ordinary built-in
style defaults, matching Heading and Body Text parents, and an unused unnumbered
outline keep Heading 1–9, Title and Subtitle available for new edits. The
heading levels, local sizes and spacing survive, and the faces follow the
editable Heading style. Writer's document-wide built-in style policy remains
diagnosed.

The same Writer configuration keeps unused Quotations, First Line Indent and
Text Body Indent available when their native parents qualify. Quotations follows
Normal for typography and keeps equal side insets and local spacing. In Word,
Body Text First Indent keeps its first-line indent and Body Text Indent keeps
its leading indent. Both follow Body Text for typography and spacing after
saving and reopening. Writer keeps these indents, line spacing and inherited
face on converted paragraphs. After a Body Text margin edit, the paragraphs
can retain their initial vertical margins when reopened in Writer. Competing
style names keep ownership of their roles.

A declared ordinary Writer Text body indent style with no local run formatting
keeps the Western face inherited from Body Text in unstyled body text. Directly
styled text and East Asian and complex-script runs use their explicit formatting.

A declared ordinary Writer Hanging Indent keeps one absolute, unled left tab stop
on the named style when the stop follows the leading indent. Existing body
paragraphs follow edits to that stop.

Ordinary body text in a declared Writer Preformatted Text style follows the named
Western face after saving and reopening. Explicit span faces and script-specific
formatting stay separate.

Ordinary Writer paragraphs using the qualified Standard style, including an immediate
bold-only automatic child, keep their Western face editable through Normal.
Explicit inline faces and script-specific faces retain their formatting.

Applied Writer Caption paragraphs can follow edits to the parent Western face.
Explicit faces, script-specific faces, caption margins and line-number suppression are retained.

Faces and direct script-specific names carry roman, swiss, modern, script, decorative
and fixed or variable pitch hints. Direct hints need a name on the same element.
Matching names merge complementary hints. Conflicts keep the first native hint or
alias with loss permission. System-family selection requires loss permission.
Exact simple Writer content duplicates without content-style font bindings share one
warning. A named paragraph's Asian or complex-script system hint shares the face
warning when alias, family and pitch match. An embedded font can supply a blank or
omitted family. Otherwise direct or inherited selection requires loss permission.

Embedded static TrueType and CFF OpenType keep bytes, aliases, permissions, subsets
and regular/bold/italic/bold-italic bindings. The font supplies missing family names,
linking flags and character maps. Explicit descriptors must agree. Bounds and
checksums are validated without decoding glyphs. Unused assets stay unbound,
identical alternatives share a binding, and competing files keep a selection
warning. Variable/CFF2 fonts, collections, web fonts, unsupported descriptors and
fonts without a Unicode family or Unicode/symbol map are omitted. Editors can
rewrite fonts on save.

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

`style:auto-text-indent` gives Japanese and Korean a one-character first-line indent and other
supported languages two characters. It requires `AutoFirstLineIndentDisregardLineSpace=true`
or absent Writer configuration. Resets restore inherited or explicit lengths. A present
configuration with the flag off or omitted uses line spacing and needs loss permission, as do
independently styled runs, opaque leading content, numbered starts and drawing labels.

Left decimal line numbers support intervals of 1–100 (default 5), positive offsets up to
22 inches, continuous or per-page counts and a named character style. `text:number-lines`
inherits and resets paragraph inclusion. Word treats zero offset as automatic. Offsets rounding
to zero use one twip with loss permission. With numbering enabled and offset omitted, Writer
hides labels and lossy conversion disables numbering.

Loss permission covers local `text:line-number` restarts in explicitly enabled groups, disabled
configurations, other margins or formats, skipped empty lines, counted text boxes, separators
and native role collisions. Qualified single-section Writer documents keep their dormant
interval and offset in an active section with Normal's line numbering suppressed. Clear
line-number suppression on Normal to resume numbering. Caption and Index remain excluded.
Other disabled profiles restore native defaults when re-enabled. Editors can paginate and
count empty paragraphs differently at section changes.

#### Hyphenation

Automatic hyphenation inherits by paragraph and story. Resets, unselected or generated paragraphs
and unused styles are inactive. Lossy conversion drops conflicts among active policies.

| Property | Supported values |
| --- | --- |
| `fo:hyphenation-ladder-count` | `no-limit` (default) or 1–65,535 consecutive lines. |
| `loext:hyphenation-no-caps` | Allow (default) or prevent hyphenation of all-capital words. |
| `loext:hyphenation-zone` | `no-limit` and omission map to native zero. Word substitutes 360 twips for zero and drops it on reexport. Positive zones of 1–31,680 twips require Word mode 12 or 14. |

Loss permission covers character, table and list-label policies, unmapped limits and either
`HyphenateURLs` value with active hyphenation. Links, text and native hyphenation survive.
Inactive paragraphs and labels allow Writer's default limits. Breaks depend on editor dictionaries.

Keeping supports `fo:hyphenation-keep="auto"`, single-column `page` and
`loext:hyphenation-keep-type="column"` in Word mode 15. It moves the word, or the line with
`loext:hyphenation-keep-line="false"`. With loss permission, keeping wins over positive zones,
disabled external leading and enabled page-start spacing. Page keeping in multicolumn layouts
requires loss permission. Writer treats it as column keeping and moves the line by default.

#### Tabs

Custom stops replace inherited sets, including empty resets. The default origin is the leading indent.

| Paragraph | Stops and inheritance |
| --- | --- |
| Unindented LTR body | Left, center and right stops with no leader or a dot leader stay editable through their owner, its immediate named child or a plain named chain. An explicit outer-margin origin also allows hyphen, underscore and middle-dot. |
| Indented body, outer-margin stops | A non-root owner supplies a positive leading indent or inherits it from its immediate non-root named parent. Intermediate styles and descendants may set bold, italic or opaque color. Bold and italic resets stay local. Right and first-line indents stay editable in a complete group. With three positive inherited indents, the owner can override either or both with nonnegative values. Hanging indents, other partial overrides and replacement sets stay direct. |

Footnote and endnote continuations need three positive indents and an outer-margin left stop
without a leader. An optional second stop is centered with a dot leader. One or two plain named
styles can connect the indent and tab owners. Existing notes with paired stops allow three.

The immediate child can set bold, italic or opaque color. Plain Latin text follows edits to
all three when the child sets them together and ancestors have no bold or italic. In existing
notes with paired stops, the child can instead set either or both first-line and trailing indents
to positive values or explicit zeros. The first stop must follow the line start. A trailing
override needs both stops inside the single-column text area. Centered text near the trailing
edge can shift across editors. On Return in a new note, the ordinary repeating successor can
inherit the stops and indents with or without those local properties. In an existing note without a
line grid, the immediate child can instead own only an exact line height when the paired stops fit the
single-column text area. Inline formatting stays direct.

Word allows 64 records per set, including clears, within ±22 inches after resolution. Paragraph
defaults select the outer margin with `text:relative-tab-stop-position` and the global interval
with `style:tab-stop-distance`. Ordinary styles ignore both. The ODF 1.4 position overrides a
conflicting legacy flag with a warning. The default graphic style's `loext:tab-stop-distance="0"`
uses the global interval for drawing labels. Cell-default intervals, other placements and
positive extension values need loss permission.

`TabOverflow` applies to custom stops. `TabOverMargin` and `TabOverSpacing` also apply to automatic
stops. These settings require loss permission even if a later edit activates them. Zero intervals
and shifted indent-relative grids need loss permission when used. Lossy conversion retains tabs,
stops and the interval.

Decimal stops require an authored `.` and explicit `en-US` on the style path. Word uses the host
separator for tabs and `decimalSymbol` for fields. Explicit dot, hyphen, underscore and middle-dot
leaders override line style. Solid, dotted and dashed single lines map to native leaders. Other
delimiters, patterns, double lines, colors and widths need loss permission.
[Host separator](https://support.microsoft.com/en-gb/word/use-decimal-tabs-to-line-up-numbers-with-decimal-points) ·
[DOCX `decimalSymbol`](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.decimalsymbol)

#### Language and text metrics

`text-autospace` (`none`/`ideograph-alpha`), `style:line-break` (`normal`/`strict`) and
`style:punctuation-wrap` (`simple`/`hanging`) inherit and reset independently. Punctuation depends
on language. On DOCX import, pinned Writer ignores off flags for autospace and strict line
breaking and reverses the hanging-punctuation flag.

Latin, East Asian and complex-script fonts and languages inherit separately. Full RFC tags win.
Numbering needs complete locales. Country or script without language needs loss permission.
The Writer default graphic style inherits the containing language if its language and country
are both `none` and it declares neither a script nor a full tag. Disabling single-word
expansion requires a centered named paragraph style with no local final-line alignment or
loss permission.

Word uses separate complex-script size (initially 12 pt), weight and slant. East Asian metrics
use separate runs and styles. Unmapped scalars follow the preceding script, initially Latin.
Script overrides and Latin fallback for labels and note marks with incompatible mixed-script
metrics need loss permission.
[ODF script classification](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-style_script-type)

| Property | Conversion and limits |
| --- | --- |
| Font size and weight | Named paragraph, character and cell styles resolve relative sizes and offsets against the script parent or family default (12 pt fallback). Native sizes use half-points. Weights 400/700 give normal/bold. Invalid weights fail. |
| Kerning and letter spacing | Inherit separately. Normal spacing resets to zero. Lengths round to twips within ±22 inches. Pixels need loss permission. Pinned Writer enables kerning at any nonzero native threshold. |
| `style:text-position` | Offset and height inherit together. Bare `super`/`sub` uses automatic alignment and size. Numeric offsets use unscaled script height. Omitted height gives 58% off baseline and 100% on it. Explicit height with automatic alignment gives a 33% rise or 8% drop. Round once to half-points. Values outside ±22 inches or 1–1638 pt fail. Relative placement needs a bound definition and compatible bound numbering labels. |
| `style:use-window-font-color` | Selects automatic color. Local RGB overrides inherited automatic color. A local selector wins over local RGB. Explicit false restores bound RGB or default black. |

Loss permission covers other numeric weights, oblique, font lists (first family survives),
relative values in automatic or default styles, list-level relative sizes and relative size with
nonzero offset (size survives). Defaults are Liberation Serif 12 pt, black, ordinary text and
zero paragraph spacing.

#### Direction and paragraph spacing

Horizontal LTR/RTL inherit and reset. `page` selects LTR. Logical alignment follows direction.
Physical alignment keeps its edge. Vertical or sideways writing, automatic direction and RTL
layout objects need loss permission.

These live body profiles start with a named owner and its immediate named child in a
master-style group with no paragraph default for the property.

| Property | Additional requirements |
| --- | --- |
| Center or physical right | Unindented LTR and plain child. An explicit LTR owner may have positive side margins and a first line at or right of the body’s left edge. Plain named chains inherit alignment and indents. Center inherits direction. Right keeps explicit direction. |
| Center or physical right with local spacing | In ordinary unindented body paragraphs, a plain child and a named child with both positive vertical margins and contextual spacing off can inherit alignment from their explicit LTR owner. The right branch requires a separate named physical-left reset. The center branch has no named alignment override. |
| Justify | Ordinary unindented left-to-right paragraphs and their plain immediate named children follow the named alignment. |
| Physical-left reset | Unindented LTR and plain child, with a qualified physical-right ancestor through plain named styles. |
| Logical start or end | Unindented. Plain named styles inherit alignment and direction from an explicit LTR or RTL owner. A terminal automatic style can keep explicit direction with both vertical margins set and contextual spacing off. |
| `fo:keep-with-next` | Active on the owner. |
| `fo:keep-together` | Active on the owner with fixed line height, Keep With Next off and widow control disabled. |

Ancestor settings and descendant overrides stay direct. Word can drop inherited-equal alignment
or Keep With Next on save. Named styles pass on top, middle and baseline character alignment.
Automatic children keep local overrides. Bottom and explicit automatic alignment keep inherited
alignment with loss permission.

Eligible named body styles and top-margin-only automatic children keep live side and first-line
indents, including in eligible cells. Master-style groups keep plain named descendants editable.
Automatic children with both vertical margins can follow indirect named chains. Local values
include explicit zero and values equal to the parent.

Live cell indents require a top-level body table whose fixed width matches its columns. A single
column supports left or center. Multiple positive absolute-width columns support center and, in
single-column body flow, left/right if the table fits. Left insets must be nonnegative and right
insets zero. Cell paragraph or text fallback, repeats, headers, merges, explicit row heights and
vertical center or bottom alignment keep indents direct.

Widow and orphan counts inherit separately. Two at both ends enables widow control, and zero
or one at both ends disables it. Other pairs keep inherited control with loss permission.
Contextual spacing suppresses adjoining margins when both paragraphs enable it and share a
named style or parent. Local margins, explicit resets and automatic run and paragraph-mark
formatting win. Conditional styles are unsupported.

Normal, proportional, fixed and minimum heights inherit. Local `fo:line-height` overrides minima
and extra leading. Explicit heights stay direct. Word can drop parent-equal heights on save.

| Height | Editable inheritance |
| --- | --- |
| Fixed and proportional in body paragraphs | Eligible named styles and top-margin-only automatic children keep fixed height, authored 50–100% and above-single spacing. Automatic children setting only both vertical margins keep fixed height. Adding `style:contextual-spacing="false"` keeps above-single spacing. |
| Fixed through named descendants | A master-style group keeps plain named descendants live in ordinary body paragraphs and on later style application, including paired vertical margins with contextual spacing off. |
| Minimum | Direct named styles in ordinary single-section body paragraphs without a line grid. With a master-style group, a plain child follows one or two named links via an editable plain intermediate when present. Named children also qualify in ordinary paragraphs of active auto-height default headers and footers without a separate body gap. |
| Fixed in drawings | Fixed run-through frames with explicit paragraph-relative offsets inherit named fixed height. Automatic children setting only both vertical margins and contextual spacing off qualify there and for fixed bottom-to-baseline inline frames in ordinary paragraphs with normal line spacing, zero outer margins and offsets. Top-to-baseline uses an unraised Word run with four explicitly zero outer margins. |

Proportions round to 1/240 of a line and lengths to twips. Nonpositive or unrepresentable heights
fail with `FormatLimit`. Standalone zero `style:line-spacing` resets to normal. Other extra leading,
nonzero pixels, font-independent spacing and combined minimum height and extra leading need
loss permission. Writer can clamp percentages below 50%.

Word uses paragraph-mark metrics for blank paragraphs and final empty lines. Font-dependent
differences from Writer defaults or break formatting, including differently styled whitespace,
need loss permission, as do joins across source sections or differing paragraph properties.
Breaks, whitespace, formatting and hidden marks stay editable.

### Links and bookmarks

Links keep labels, formatting, whitespace, tooltips, target frames and supported on-request, new
and replace behavior. Repeated destinations share relationships. Relative links escaping the source
package rebase to the target package. Targets stay unopened. Word’s Hyperlink style keeps the opaque
color and single underline of ordinary Writer body links that declare Internet Link. Explicit span
paint stays separate.

Point and range bookmarks support forward links and overlapping or cross-paragraph ranges in one
story. Safe ASCII names up to 40 characters survive. Renaming and collision resolution are
deterministic. Internal links update. External deep links need the converted name. Self-links target
the document start. Duplicate or unbalanced identities fail.

Unmapped package/object/heading fragments, XML-ID/RDF semantics, named anchors,
automatic activation, and visited styles require loss permission and keep the
label. Tooltips over 260 characters and frame names over 255 are omitted with
warnings.

## Lists, headings and tables

### Lists

Numbering keeps nine levels, headers, multi-paragraph items, continuation, starts and restarts.
The first direct paragraph advances the counter. Sublists alone keep implicit ancestors.
Explicit continuation overrides the flag and works across gaps. Named and automatic scopes,
inherited levels and declaring-part font aliases survive. Active levels above nine and
out-of-range counters fail. Extra definitions and names beyond 253 UTF-16 units need loss
permission. Shortened names retain character boundaries, bindings, counters and commas.

Labels support decimals, repeated Latin letters (a…z, aa, bb…), Roman numerals, suppression and
Unicode bullets. Modern alignment keeps indents, margins, tabs, separators and fonts. Legacy
alignment keeps the minimum distance. Physical alignment in mixed-direction levels and first-line
offsets with reserved label space need loss permission.

Separators survive visible labels and, with `NoNumberingShowFollowBy`, empty labels. The flag
also allows tabs after empty labels. `TabAtLeftIndentForParagraphsInList=true` enables the
hanging indent and list stop. Later stops require loss permission when Word mode 15 uses an
indent Writer skips. With the indent stop off, body tabs between a stop inside the indent and
a later list stop also need loss permission. Authored tabs stay editable.

| Label format | Behavior |
| --- | --- |
| `number:num-list-format` | Keeps literals and reordered or repeated placeholders. `style:num-list-format-name` overrides legacy affixes and display level. Declaring-part names override common styles. Suppressed counters and references above the current level contribute no number. Numeric bullet placeholders and literal percent-digit sequences need loss permission. |
| `loext:num-list-format` | Replaces affixes with a format using `%1%`–`%9%`. Suppression keeps inferred outer affixes for the current counter and removes ancestor literals through the next percent sign. Unavailable levels warn and stay literal. Trailing suppressed references, named-format conflicts and inline bullet formats need loss permission. Conflicts keep the named format or bullet. Word can drop repeated current-level placeholders on renumbering and save. |

Literal labels survive. Bound text can replace missing ancestors while the current counter stays
live. DOCX stores the full pattern. Word can truncate patterns beyond 31 UTF-16 positions, show
placeholders after the ninth literally or drop line feeds. Each placeholder counts as one position.
All three cases need loss permission. Word keeps numeric labels together. Breakable bound labels
with `UnbreakableNumberings=false` need loss permission and keep live numbering. Writer can wrap
labels when the flag is absent.

Affixed and supplementary-plane bullets use constant templates. Embedded PNG or JPEG bullets with
explicit dimensions remain editable with loss permission, subject to editor size and position.
Other images, synchronized letters (aa, ab, …), cross-level consecutive counters, item overrides,
numbered paragraphs, relative bullets other than 100% and percent affixes need loss permission.
Item text survives.

### Headings

Outline levels 1–9 share counters with their heading-style overrides. The outline style controls
labels and layout. With `UseOldNumbering=true` or an absent flag in Writer settings, missing
ancestors show start minus one and their first headings use start. Otherwise missing ancestors
consume the initial values. Higher headings reset lower levels. Suppressed counters stay put.
Only enabled restarts use their specified start or zero. List counters survive nested headings.

Paragraph defaults keep outline metadata. Existing body paragraphs suppress inherited levels.
Extra definitions need loss permission, and active levels above nine fail. Heading IDs,
conditional styles and broader heading references remain outside the profile.

### Tables

- **Structure.** Tables keep up to 63 columns, rectangular merges, unmerged repeats, nesting,
  paragraphs and lists. Out-of-grid or overlapping merges, missing covered cells and vertical
  merges in repeated rows fail. Missing trailing cells become empty. Repeated XML identities
  warn and bind to the first.
- **Styles.** Cells resolve parent, row, column and family properties and resets. Paragraph
  and span formatting overrides cell text styles. Table-style identities survive, table names
  become captions, and row, column and cell styles store resolved properties.
- **Layout.** Physical widths, alignment on both axes, indents, row heights and splitting,
  contiguous leading headers, fills, padding and basic borders stay native. Fixed widths
  support weights. Fixed and minimum heights inherit separately. Optimal rows grow from their
  minima. Heights max out at 31,680 twips. Fixed heights round to at least one twip.
  In direct paragraphs of qualified fixed-width body tables, named absolute tabs and inherited
  indents stay editable when the stops fit the cell. This covers left-aligned tables and centered
  tables with multiple absolute columns whose total width fits the body.
  An immediate named child can keep local bold, italic or opaque text color while
  inheriting those tab stops and indents.

With loss permission, direct `tb-rl` maps to editable `tbRlV` in unmerged, unrepeated,
top-aligned cells in fixed-height body rows of a left-aligned fixed body table with multiple
absolute columns and collapsed borders. Line and row geometry can differ. Other `tb-rl`,
including inherited values, is omitted. Writer can resave `tbRlV` as `tbRl`, changing glyph
orientation in Word.

Collapsed borders choose the wider exact-decimal edge before rounding and assign one owner.
Excess comparison precision fails. Explicit sides override shorthand. Stroke order is independent
of ownership. Without components, [double borders](#character-and-paragraph-formatting) divide
generic width into two strokes and a gap of 0.25–12 pt each. Word can draw competing partial
borders separately. Lossy conversion keeps source borders for ownerless merge segments. Separate
borders, table formulas and types, covered-cell content and styles, noncontiguous headers and
weights without a total width also require loss permission.

## Pictures, pages and stories

### Pictures

Manifest PNG, JPEG and SVG bytes survive, including unreferenced images. Package IRIs allow escapes
and dot segments. Validation rejects missing members and malformed containers and checks SVG XML
without decoding pixels or resolving resources. The first supported alternative wins. SVG uses Office
2019+ binding and the first later PNG or JPEG fallback when available.

Pictures keep inline, paragraph, character and page anchors, fixed sizes, supported reference areas,
alignment, offsets, stacking, mirrors, metadata and whole-image links. Square, top-bottom and
run-through wrapping stay native, including explicit unlimited paragraph counts. Finite counts need
loss permission. Repeats get unique IDs. Before first-page body blocks, standalone frames use the
first paragraph or a one-twip carrier. Later frames need explicit page sequences.

Nonpositive 32-bit `ImagePreferredDPI` uses Word's default insertion size. Positive values need loss
permission. Existing picture sizes survive.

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

Word 2010 and later can edit rectangles with square or circular rounded corners,
full circles and ellipses, straight lines, and enhanced rectangles with full rectangular
paths and text areas and standard connection sites. Enhanced rectangles include
Writer's literal view box and imported width and height guides. Shapes use the
[anchors and wrapping for pictures](#pictures). Nested groups keep order, geometry,
names, alternative text and embedded pictures. Labels keep paragraphs, supported
styles, spans, links, spaces, tabs and line breaks. Shapes keep solid fills and
strokes, opacity, line width, supported shadows and text insets. The `lr-tb`
graphic default uses native orientation. Other writing modes, drawing overrides,
empty or collapsed groups, independent child anchors, group effects, transforms
and other contours need loss permission.

Grouped connectors keep straight routes, up to five orthogonal segments, or one to
four open cubic segments matching a DrawingML preset within 0.02 mm per control-point
axis. Ends attach at ordinary sibling rectangles' side midpoints. Explicit sides
allow two twips per axis of Writer rounding. Inferred sides need a unique match within
0.01 mm per axis. Word reroutes after edits. Writer import can lose attachments.

With loss permission, unqualified routing distances or endpoints keep saved routes
and qualified sites. Standalone connectors become editable straight lines and qualified
single open paths become freeforms, including cubics outside the presets. Both
detached forms lose routing and attachments. Writer inline paths can use the saved
baseline for missing starts when end displacement agrees. Two standard rectangle sites
in one paragraph can establish a shared translation for free-floating paths with fixed paragraph offsets.
Square-wrapped paths can overhang horizontally on fixed-margin single-column pages.
Unsupported routes warn and are omitted.

Text frames keep fixed width, fixed or content-sized height, inline or floating
placement, solid backgrounds, uniform borders and padding. Fixed frames can join
groups. Stories keep supported paragraphs, lists, tables, links and inline pictures.
With loss permission, pictures attached directly to a fixed run-through frame keep
offsets from its edge, content area or horizontal margins when insets are known.
A visible uniform border contributes its width when it replaces a drawing stroke.
Pictures on the frame's side of body text share a resizable, editable group with
native stacking. Separate layers with explicit paragraph offsets stay anchored
when the frame moves. Other floating pictures become inline with loss permission,
in a separate paragraph when standalone.

In a single-column body, Word sizes unbounded nonwrapping frames using available
width and font metrics. Lossy sizing keeps content and editability. Fixed-width
frames wrap nonwrapping text. Variable width bounds, tables or manual line breaks
in automatic-width frames, and `FrameAutowidthWithMorePara` also warn. With that rule,
frames with multiple paragraphs use the container width. Equal positive bounds can
fix width or height. Auto-height needs a positive extent for text and padding. With
loss permission, it omits caps and uses positive minima as initial heights.

Named fixed-size floating frames form editable chains within the body or a single
header or footer. Continuations may have an empty placeholder paragraph. With loss
permission, unmapped chains keep separate stories and repeated linked frames bind
only the first expanded copy. Nested text boxes require loss permission.

### Equations

Inline MathML and frames linked to manifest-declared formula directories become editable Word math.
StarMath must match supported MathML in `func` spelling, brace direction and both operand scopes.
With loss permission, unverified StarMath and unsupported MathML keep any supported preview and omit live math.

- **Tokens and grouping.** Identifiers, numbers, fixed operators, text, rows and square or indexed
  roots. StarMath also supports escaped quotes in quoted text, decimal and scientific numbers,
  infinity, Greek names, unary signs and Latin trigonometric, exponential and logarithmic keywords.
  Juxtaposition keeps groups, including functions with differentials.
- **Fonts and variants.** MathML tokens and `mstyle` support normal, italic, bold and bold italic.
  Sans-serif and monospace use native alphabets where available or editable text runs. StarMath
  `bold`, `nbold`, `italic` and `nitalic` scope weight and slant independently. `font serif`,
  `font sans` and `font fixed` apply to identifiers, numbers, function names and quoted text.
  Greek symbols and operators retain native styling. Formula settings supply fonts. Liberation
  Serif, Sans and Mono map to Times New Roman, Arial and Courier New, respectively. Other retained
  fonts depend on availability.
- **Color and size.** Both formats color tokens, fraction rules, radicals and delimiter marks. StarMath RGBA keeps transparency. Separately colored delimiter marks use literal
  operators with loss permission. MathML point and percentage sizes and StarMath `size` use
  half-points. Fractions and scripts keep explicit operand sizes. Relative StarMath sizes use
  declared base and script sizes or Writer defaults.
- **Scripts and fences.** One script pair per side and ordinary centered scripts allow mixed placement and missing slots. Right-side `rsub`/`rsup` and
  `sub`/`sup` accept either order.
  `mfenced` and expanded operator rows keep paired or one-sided fences and uniform separators including `mline`. Mixed separators use diagnosed literal tokens.
  Fixed and growing edges, including nested pairs, keep independent sizes.
- **Fractions and hidden math.** Barred, barless and bevelled fractions survive. Custom rule
  thickness or argument alignment needs loss permission. `over`, `frac` and `wideslash` keep
  grouping, `binom` stacks two rows, and `/` and `slash` stay linear. Multiplication, division
  and fixed reverse slashes keep glyphs and grouping. With loss permission, `widebslash` keeps
  both operands and a fixed reverse slash. `mphantom` and `phantom` reserve space for editable
  hidden expressions.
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

Pages keep dimensions, margins, orientation, vertical alignment and supported numbering. The
explicit default layout takes precedence. The first-block master or Writer's last `Standard`
supplies initial pages and stories. A nonempty `style:display-name` takes precedence over
`style:name`. Paragraph and table masters start pages, including repeats. Cell masters are inactive.

Numbering restarts need page starts. `auto` clears inherited breaks and restarts, and both
`fo:break-before` and `fo:break-after` can appear together only with this reset. Geometry changes,
masters, restarts and table boundaries use section controls. Ordinary page breaks keep the same
section. Later master-bound restarts keep shared stories and margins in odd/even sections with
parity pages.

Named Page Before stays editable through a plain immediate child in grid-free, single-column
body flow, including a child reset with `auto`. Visible, unprotected sections with shared
geometry support one chain up to three levels or independent two-level chains. Two chains with
one owner, or three or more chains, each need an active break. A later active break from the
same owner can keep a first-paragraph break dormant. Incompatible descendants, other nesting
or stories, tables, headings, section-entry controls, active break-after, column breaks, masters
and restarts use direct breaks or sections.

- Horizontal grids need compatible metrics, explicit base height and zero ruby height. Disabling
  snapping clears inherited and cached flags. Centering, ruby baselines, visible or printed rules,
  and snapped exact, non-100% proportional or above-pitch minimum spacing need loss permission.
  Margins, spacing and pitch within native bounds survive. `MsWordCompGridMetrics=false` affects
  CJK metrics even outside grids.
  Ordinary body paragraphs on a compatible grid follow named snapping changes through an
  immediate child or one plain named intermediate style. An unindented, left-aligned child
  can also retain independent positive vertical margins with contextual spacing off. Word may
  remove a child setting when it matches the parent on save.
- `TreatSingleColumnBreakAsPageBreak=true` keeps qualified later paragraph breaks live. They start
  a page in one column and advance a column after widening. With `false` or omission, they stay
  dormant. Leading breaks, body-boundary break-after and breaks before tables need loss permission.
  Supported multicolumn breaks stay native.
- `text:page-sequence` keeps blank pages, masters, ordered page-anchored drawings and named-frame
  links. Flowing body blocks are incompatible. Unsupported anchors and drawings need loss permission.

#### Margins, gutters and borders

Mirroring swaps side margins and gutters on even pages. Mixed policies keep the first, and
mirrored top gutters fold into the top margin, both with warnings. Moving the ODF gutter out of
the DOCX margin keeps body area and columns. `style:margin-gutter` and `loext:margin-gutter`
inherit from page defaults and reset at zero. `GutterAtTop` overrides the writing direction's
binding side. Gutters must be nonnegative and fit the binding margin. Geometry must fit the
22-inch/twip limits. Negative margins become zero with a warning. Unsupported flow needs loss permission.

Body insets include border widths and padding. Solid, dashed, dotted and
[supported double borders](#character-and-paragraph-formatting) stay editable. Word accepts one
origin using either text padding or page margins. Incompatible offsets and unequal mirrored
horizontal insets need loss permission but keep exact body insets. Black lower-right shadows stay
editable when equal offsets match each stroke within half a twip. Other shadows need loss
permission. A single unblurred shadow keeps its insets when omitted.

#### Columns, sections and protection

Named sections become bookmarks with live region links. Sections flatten equal columns and gaps
or positive weighted columns with adjacent indents. Unstyled nested sections use one column,
then restore the enclosing columns. Continuous and page boundaries attach to a paragraph or a
one-twip carrier after a table. Final columns can restore directly. OOXML allows 32,767 columns
and Word supports 45. Unequal columns store their count and fixed widths. Margin or gutter edits
can resize them differently.
[Word's explicit count requirement](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/ef7027d4-e05d-473b-8777-dcc2aee91935).

Active separators become centered black rules between occupied columns with loss permission.
Width, pattern, position and extent can differ, especially in asymmetric layouts. Disabled and
zero-size separators stay off. Column breaks override separator changes.

Password-free protection keeps body regions across text, lists, tables and supported column
boundaries, including defaults, nested exceptions and adjacent or terminal locks. Word can
split nested ranges into editable fragments. Password keys, empty ranges and cell,
secondary-story or history protection need loss permission.

Loss permission covers different automatic masters, side-only pages, outer indents, unbalanced
columns, conditional, hidden or linked sections, cell column/page changes and incompatible
boundaries. Cached section text survives. Links stay unopened. Invalid, cyclic or missing
references and unrepresentable geometry fail.

#### Page backgrounds

Opaque full-page fills become editable page color. Master-linked automatic drawing-page fills
override local fills and warn on conflict. `transparent`, drawing `none`, zero opacity and empty
background images without local fills clear the page. LibreOffice inputs or `PrintPageBackground`
declarations can fall back to default paragraph shading.

With loss permission, an explicit translucent full-page solid drawing fill blends against white
when it is the only background. Other translucency uses a solid color. Mixed colors, border-clipped
fills, unqualified linked styles and nonempty images need loss permission. `PrintPageBackground`
is inactive without paint. With paint, it needs loss permission and Word's preference applies.

### Headers and footers

Ordinary, left and first stories keep links and images. Missing variants use the ordinary story.
Absent and disabled stories clear inheritance, with disabled content kept in unused parts.
Master changes control first-page activation. Continuous column sections inherit stories.
Paragraphs, lists, tables, pictures, headings and navigation keep part-local styles and
separate heading counters.

Margins, borderless tables and one-twip carriers keep fixed and minimum heights, body gaps,
indents and dynamic spacing. Story and body heights must be positive. Nonzero outer margins,
borders, backgrounds, padding, page or column controls, notes and variable updates need loss
permission. Automatic next masters with different stories are unsupported.

### Footnotes and endnotes

Body notes keep editable references, cross-story links, separate parts and custom marks.
Decimal footnotes start at one at the page bottom, and lower-Roman endnotes start at one
at the document end. Footnotes can restart at one per page. LibreOffice `meta:generator`
selects a zero-based offset. Other inputs declare the first number. Repeats get distinct
IDs and bodies, and custom marks leave counters unchanged.

Nondefault continuous Roman or decimal numbering without an active endnote needs loss permission.
A first insertion can use the authored section settings. Writer can drop them if the DOCX is
saved before that insertion.

`text:citation-body-style-name` styles references and `text:citation-style-name` styles note marks.
A qualified named `text:default-style-name` supplies new paragraphs through Footnote Text or Endnote
Text, alongside distinct existing Writer Footnote or Endnote paragraph styles. Native name conflicts
or incompatible parent layout leave native insertion behavior. With loss permission, a noncontextual
creation style can continue to a named contextual style with positive margins above and below.
The contextual style can repeat or lead to an ordinary repeating style with zero margin above and
positive margin below. The latter requires zero margin after the creation style. Word follows later
named-style edits. Writer can retain direct spacing from the second consecutive contextual paragraph
or from a saved note's last terminal paragraph, then copy terminal spacing on the next Return.
DOCX citation size and endnote pagination can differ.
A creation style or its ordinary repeating successor can inherit named script fonts, languages,
sizes and color when the Latin and East Asian sizes match. A complete local East Asian locale,
an East Asian or complex-script face, or an absolute complex-script size can remain independent.
Word can carry a typed locale into the next paragraph and render newly typed Arabic at the
shared size in left-to-right notes.
A named style that adds only an exact or minimum line height keeps it editable in direct note
continuations. An immediate child can add a positive top margin and zero bottom margin with
contextual spacing off. The first, numbered paragraph keeps its direct line spacing.
On Return, a new footnote or endnote can inherit that named minimum line height into its
ordinary repeating successor with the same margin and contextual spacing requirements.
An ordinary repeating successor can keep an independent positive top margin, zero bottom
margin and contextual spacing off with one inherited absolute left tab without a leader and
fully inherited positive leading, trailing and first-line indents.

- `NoGapAfterNoteNumber=true` keeps native spacing. Lossy conversion can drop the automatic
  gap and preserve the note, indent and authored whitespace. `FootnoteInColumnToPageEnd` uses
  mode 15 and one note column per section on single-column pages with multicolumn sections.
  Multicolumn pages, positive hyphenation zones, disabled external leading and enabled page-start
  spacing need loss permission.
- Section or chapter options, note masters, affixes, synchronized letters, continuation notices,
  nested notes and notes in headers or footers need loss permission. Inline pictures survive.
  Floating pictures become inline with loss permission. An unlabeled fixed opaque solid rectangle at
  the inline baseline can retain size and paint as SVG in the absence of stroke, shadow and
  transform. Other shapes, groups and frames keep ordinary label text with loss permission.
- Complete separators keep solid or disabled paint, RGB, thickness, alignment, spacing and 0–100%
  body-relative width in 0.1% steps. The initial selected body layout supplies ordinary and continued
  separators, including for new notes. Conflicting layouts, patterns, incomplete declarations and
  unsupported percentages need loss permission. Zero maximum note area is unbounded. Finite caps
  are unsupported.

## Comments

Main-story comments stay editable across paragraphs and tables. Repeats get separate bodies and IDs.
Paragraphs and lists keep supported spans, links, bookmarks, fields and PNG/JPEG/SVG pictures.
Resolved formatting stays fixed during native style edits. Thread anchors need plain bodies in
top-level paragraphs or the table cells described below.

| Form | Supported anchors |
| --- | --- |
| Resolved standalone | One unique anchor. Absent or false resolution stays open. |
| Same point | A named root and up to three immediately following unnamed replies, all open or all resolved. |
| Enclosing reply | One reply encloses the named root's plain text range. |
| Shared edge | One open named root and one open named reply share an edge. Direct plain text extends one range at the other edge. |
| Separate replies | Up to eight open named replies inside one open named root, or two named replies with exactly one resolved in Word mode 15. Direct plain text separates replies and fills both root-only edges. |
| Shared range | Two to eight replies. The root starts first or last. Ends follow opening order or its reverse. Two replies allow up to two direct text-only styled spans or one direct tab between plain text. Larger threads use plain text. |
| Table cell | Direct paragraph in an unmerged, nonrepeated cell of a top-level body table. Up to three same-point replies, with the first optionally named. Up to three shared-range replies use the marker order above and up to two direct text-only styled spans. Two replies allow two direct tabs, and three replies allow one. Tabs require text on both sides and plain text between them. |

Replies reference the root's name and usually share its resolution state. Mixed states qualify for
the two-reply profile above and for four replies sharing a plain body range. Resolved body threads
need a table-free layout. Resolved comments normally require Word mode 15 with justified shrinking.
The plain four-reply mixed range can also use mode 14 with external leading and justified shrinking
explicitly off. Mode 14 excludes lists, regions, explicit page sequences and page-wide footnotes.
Drawings, positive paragraph hyphenation zones, deferred list tabs and enabled page-start spacing
exclude the mapping. Other replies and resolved comments need loss permission.

Author and initial limits are 255 and nine UTF-16 units. Missing authors become empty strings.
Initials and dates stay optional. Dates require positive four-digit years. Hour 24 advances to
midnight, preserving fractions and offsets. Invalid values fail.

Each range needs a unique name and stays in one story. Points can repeat names. Unmatched ends are
ignored. Within repeats, extra starts become points and extra ends warn and are omitted. Loss
permission covers anchors in notes, headers, footers, frames and comments, plus unmapped blocks, box
geometry, initially open boxes and date captions.

Ordinary body paragraphs support these comment anchors in plain inline deletions.
A Writer helper at a historical start cannot have a live annotation or reference.

| Anchor | Supported deletion profile |
| --- | --- |
| Contained | One point or nonempty range strictly inside the deletion, or two distinct Writer points separated by text. |
| Contained range and point | A complete historical range starts at an obsolete Writer bookmark from an earlier annotation. Text separates it from one point on either side. |
| Crossing | A Writer helper starts the range in a once-used deletion and the end lies in the same live paragraph. Two ranges can share a surviving start with distinct ends. Two deletions can each hold a start if the first range ends before the second deletion. |
| Crossing with points | One crossing range shares a deletion with one or two distinct interior points separated by text. |

A crossing helper can sit between two direct text-only styled spans. The live start can be direct
or in an annotation-only styled span. A separate styled span can hold surviving text before the
direct end. Other boundary anchors and mixed deleted content need loss permission. Acceptance
removes contained comments and keeps crossing ranges. Rejection restores contained anchors with
deleted text and crossing starts by name.

A single interior Writer point in styled deleted text needs loss permission. Word keeps one review
action. Writer can split it and leave the point and some text pending after acceptance. An interior
range in a once-used deletion can span up to four named text-only spans, including a start-only span.
Its Writer helper must be unused. Change recording requires loss permission. Removing the pending
comment and reopening in Writer can recreate a point and split the deletion.

## Tracked changes

Main-story and note insertions and paragraph-based deletions stay editable. Changed
paragraph marks preserve joins and restored breaks across paragraphs and repeated cells.
Deleted content keeps supported spans, links, fields and PNG/JPEG/SVG pictures. Authors
are required. Dates and authors follow the [comment limits](#comments). Editors can
add a caret paragraph to an empty story.

### Stacked changes

An inline deletion used once can retain an earlier insertion when Writer records both
attributions in one change region. In the main story or a surviving note, the deleted
content can be plain text with wholly contained bookmark ranges, or a mix of plain text,
named spans, direct web links and links to live bookmarks. One contained range can surround
one or two named spans in otherwise plain deleted text. Mixed spans need non-whitespace text. Rejecting the deletion restores the styled text and links and exposes the insertion
as a separate review. Other attachments need loss permission to omit earlier history.

With loss permission, a hyperlink containing only the three revision markers can retain
the deleted link and both attributions when its destination and link styles match the
historical link. Its content can combine plain text, spaces and sibling named text
spans. On DOCX reopen, Writer can extend the destination
to following text after accepting the deletion and drop the restored link and formatting
in a footnote. Word can review the earlier insertion in separate fragments.
An interior deletion point can also keep a live named span on each side and one
direct tab or manual line break between historical text runs.
Word reviews the linked fragments separately. Writer can drop part of the
surviving link when it reopens the converted footnote. When restoring two historical
runs, Writer can also lose part of the restored destination or flatten their footnote styles.

A formatting range with a saved prior text style can retain an earlier insertion in the
same record. A missing prior style fails. A once-used inline deletion can also keep
an earlier format change when one styled fragment lies between adjacent reviews with
the same prior style, author and date. Writer rejection restores the text with the
format review pending. Other formatting attachments need loss permission. A character
format change within one ordinary paragraph restores prior properties and can yield
separate native run and paragraph-mark revisions.

### Structure and stories

- **Paragraphs.** A once-used leading deletion keeps two plain body paragraphs under one
  review. The first and empty join use the surviving style. The second may differ only
  in named alignment, left indent and spacing before.
- **Moves.** One plain body paragraph can move across its immediate neighbor. Its source
  point and full destination share move identity, text and attribution. Both paragraphs
  use Default or Writer Standard, up to 512 printable ASCII characters, single spaces
  and an empty same-style join. An upward move can keep a separate inline insertion
  after surviving source text. Other moves keep supported changes with loss permission.
- **Rows.** Native changes require unmerged, unrepeated body rows outside headers, shared
  cell attribution and `loext:text-changes-only=false`. Deletion needs one plain deleted
  paragraph per cell. Insertion needs one terminal U+200D in the first cell's insertion
  and at most one plain insertion per other cell. Other row changes keep supported text
  history with loss permission.
- **Numbered items.** A plain middle item in a top-level body list keeps decimal labels
  with a period when the item and empty join share list and paragraph styles and the
  change is at the next plain item. Reject restores the counter through contiguous plain
  same-style items up to an explicit restart or list end, optionally across one explicit
  backward continuation into a matching root list. A qualified historical restart keeps
  a separate numbering review. Other restarts keep the surrounding counter. Nested lists,
  overlaps, unresolved continuations and incompatible changes need loss permission.
- **Page stories.** Ordinary paragraphs in visible default, first-page and even-page
  headers and footers keep local insertions, deletions and marks. Word records
  document-wide. Conflicting story settings need loss permission.

### Anchors in deletions

An ordinary inline body deletion can keep static string getters in plain text and direct
named spans. A once-used deletion can bind contained bookmark points and ranges around
plain and styled text when all its getters and bookmarks qualify. Nested and overlapping
ranges keep their endpoints. Word can expose an empty pending range or keep a boundary
point on acceptance. Dangling references, crossing markers and other variable bindings
need loss permission.

With loss permission, a once-used inline body deletion can keep footnotes and endnotes
alongside plain text or direct named text spans. A named span can wrap one note anchor.
When a separate note-reference style applies, the anchor keeps the span's formatting directly.
Deleted note bodies retain named lists with unnumbered continuations, numbering restarts
and up to nine inherited levels. Tables with direct rows and unmerged text cells stay in
the restored note in Word. Writer can drop these tables on import.
Note paragraphs keep two levels of named text spans, spaces, tabs, line breaks, direct
HTTP(S) links and retained bookmark links. Text cross-references to live body bookmarks
and direct getters for document-wide strings keep their bindings. Direct citation references to surviving notes
remain live in Word. Writer can keep the saved citation and discard its field on DOCX reopen.
Direct decimal page counts in restored notes update with pagination. Word can save a
provisional page count before layout. Direct inline PNG, JPEG and SVG pictures keep their
own note relationships and editable dimensions. An SVG can retain its following raster
alternative. Unresolved cross-references and formula displays keep their saved text.
Custom marks contain one to ten UTF-16 units without
whitespace or control characters. References, bodies and text share one review action. Word can count pending automatic notes when
numbering later notes. Writer can lose custom marks when reopening ODT history or keep
them as separate text in DOCX. References to its ambiguous historical note placeholder
keep their caches with loss permission.

A plain deletion can also keep one interior point comment and one static string getter
in either order. Word can retain the historical cache after a variable edit and rejection.
Writer can split the imported deletion into separate actions.

### Recording and fallback

`text:track-changes` defaults to true in a tracked-change declaration. Markup defaults to
shown. See [`ShowRedlineChanges`](#editing-view-and-saved-state). Empty
`RedlineProtectionKey` leaves tracking unlocked. A nonempty key needs loss permission and
keeps recording without the lock.

Ranges must balance within a story. Marks without scoped declarations are ignored. Loss
permission covers crossing repeats, overlapping marks, empty or unattached changes,
unqualified formatting, tracking in comments or other secondary content, unqualified
mixed or structural histories and anchors outside the [supported comment profiles](#comments).

## Fields, properties and indexes

Fields keep authored caches, request recalculation by default and lock fixed values. Invalid
flags, typed values and markup in character-only fields fail. `FieldAutoUpdate` is inactive
without refresh-dependent fields. Manual refresh keeps caches for body bookmark text, simple
variables, sequences and sequence references. Automatic editing refresh, secondary stories
and manual refresh mixed with live pagination or metadata require loss permission.

| Source field | Native mapping and limits |
| --- | --- |
| Page number/count | `PAGE`/`NUMPAGES` with numbering switches. Adjacent or adjusted pages use diagnosed caches. |
| Bookmark/note reference | `REF`/`PAGEREF`/`NOTEREF` for text, citation, page or direction, including forward targets. Missing targets and unsupported formats use diagnosed caches. |
| Date/time | `DATE`/`TIME` with scoped Gregorian pictures, language and color. Typed XML values are independent of caches. |
| Metadata | Built-ins or `DOCPROPERTY` keep fixed/live state and caches even without `meta.xml`. [Document properties](properties.md) |
| Simple string variable | A main-body literal `SET` binds later display and getter `REF` fields. Edited setters update bound fields. Inserting a setter keeps existing bindings. |
| Static string user variable | `docVars` and cross-story `DOCVARIABLE` getters. |
| Basic sequence | `SEQ` supports ODF/OpenOffice increments, repeats and nonnegative resets with Arabic, Roman or Latin numbering. Bookmarks and `REF`/`PAGEREF` bind named value, page and direction. |

Page and reference fields work in body text, spans, links, lists, cells, secondary stories and
notes. Repeated identities bind to the first copy and warn. Gregorian pictures cover two- and
four-digit years, numeric and named months, days, weekdays, hours, minutes, seconds and AM/PM.
Picture literals escape independently of field arguments. Adjustments, alternate calendars,
elapsed or fractional seconds, automatic ordering, conditional styles and apostrophes use caches.

Computed, numeric and temporal variables, chapter sequences, caption/chapter projections,
interactive inputs and getters before assignment or outside the main body use caches. Hidden
setters and case-safe aliases still bind. Updates in omitted structures or outside the main
body invalidate definitions. Missing or duplicate declarations and type conflicts fail.

Document-wide TOCs select headings, named paragraph styles or both. Heading fields retain
outline bounds and links. Style fields include automatic and contextual variants. Disabled
selectors have no effect. Word's 255-character argument carries names and levels and regenerates
with the editor's list separator. Mixed selection within the requested depth needs matching
native outline levels. A heading selected twice uses its outline level.

Loss permission covers style classes, ambiguous names, `Normal` (including unstyled paragraphs),
secondary-story styles and levels beyond the selected depth or Word's nine levels. It also
covers marks, chapter scope, margin-relative tabs, other index types, nested indexes,
secondary-story and cell indexes, and non-paragraph caches.

Level templates retain links, dotted right-edge page numbers and one contiguous range without
numbers. Matching outlined styles allow a decimal chapter number and space. Generated TOC
styles inherit compatible formatting and copy custom tabs. Word supplies the right-edge tab.
With custom stops, page numbers regenerate when the first saved entry has one dotted right tab.
Conflicting styles and other templates require loss permission. Unsaved Writer `Contents`
styles inherit `Index` with 5 mm indent steps. Unsaved `Index Link` is a plain link. Declared
styles keep their formatting.

Titles stay outside the field, and nonempty creation titles require loss permission. Clean,
unlocked fields retain text, tabs, formatting, links, nested fields and stale entries. Nested
live fields start clean. Empty caches use one-twip carriers. With loss permission, unsupported
generation keeps supported caches as ordinary content. Indexes follow section protection.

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
