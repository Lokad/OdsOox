# Text-document conversion: ODT → DOCX

See the [usage example](../README.md#use-the-library) and
[stream and memory contract](memory.md) for `TextDocumentConverter.ConvertAsync`.

ODT input uses ODF 1.2–1.4 ZIP32 with matching mimetype and manifest identities.
The reader checks XML, paths and CRCs. Encryption and ZIP64 fail. Empty script
and event registries are accepted. Script code, event bindings and unknown
registry content are omitted with loss permission.

## Document settings

`settings.xml` accepts XML whitespace and rejects malformed or duplicate values.
Flags are Booleans. `PrinterIndependentLayout` is a string and
`CharacterCompressionType` is a short. Signed 32-bit revision IDs sort as unsigned.

### Editing, view and saved state

| Setting | DOCX behavior | Cases requiring loss permission |
| --- | --- | --- |
| `InBrowseMode` | Selects web or print view. | |
| `ShowRedlineChanges` | Sets revision visibility independently of recording and comments. | |
| `LoadReadonly` | `true` recommends read-only opening. | |
| `ProtectForm` | Enforces form and section protection while leaving other sections editable. | Disabling enforcement for protected sections. |
| `ProtectBookmarks`, `ProtectFields` | `false` uses native defaults. | `true`. |
| `EmbedFonts`, `EmbedSystemFonts` | Separate font and system-font embedding preferences. | |
| `EmbedOnlyUsedFonts`, `EmbedLatinScriptFonts`, `EmbedAsianScriptFonts`, `EmbedComplexScriptFonts` | Accept unrestricted embedding (`false`, `true`, `true`, `true`). See the [font profile](#text-styles-and-navigation). | Other values. |
| `RsidRoot`, `Rsid` | Keep root and session IDs. | Zero IDs, sessions before the root, Writer-specific run or paragraph markers. |
| View area | Four signed 64-bit zeros use the native default. | Nonzero or incomplete rectangles. |
| `IsLabelDocument` | `false` uses ordinary editing. | Synchronized labels. |
| `SaveGlobalDocumentLinks` | Inactive in ordinary ODT. Master-document packages are unsupported. | Enabled `text:global`. |
| Database settings | Empty names and commands, command type zero. `EmptyDbFieldHidesPara` is inactive without database display fields. | Other values. Field caches and paragraphs survive. |

### Typography, paragraphs and tables

| Setting | DOCX behavior | Cases requiring loss permission |
| --- | --- | --- |
| `AddExternalLeading`, `UnxForceZeroExtLeading` | `AddExternalLeading` inverts `noLeading`. | `UnxForceZeroExtLeading=true` with active external leading. |
| `MsWordUlTrailSpace`, `MsWordCompTrailingBlanks` | Control trailing-space underlining and retain native alignment and underlining, respectively. | `MsWordCompTrailingBlanks=false`. |
| `DoNotJustifyLinesWithManualBreak` | Suppresses justification at manual breaks. | |
| `JustifyLinesWithShrinking` | `true` uses mode 15 for justified paragraphs and styles. `false` uses legacy justification. | Conflicting modes. Alignment survives. |
| `UseVariableWidthNBSP` | Keeps Word's fixed-width nonbreaking spaces. | `true`. |
| `IsKernAsianPunctuation`, `CharacterCompressionType` | Requires run kerning for punctuation. Compression is `0` (none), `1` (punctuation), `2` (punctuation and kana). Pinned Writer ignores both DOCX controls. | |
| `BalanceSpacesAndIdeographicSpaces` | Balances half-width and full-width spaces. | |
| `AddParaTableSpacing` | `true` adds adjoining margins. Otherwise Word takes the larger. | |
| `HeaderSpacingBelowLastPara` | On the final non-table paragraph in an active header or footer, `false` or omission clears after-spacing. `true` adds proportional leading above 100% to the margin. Direct spacing keeps named margins editable. | Unresolved or unrepresentable leading. |
| `AddParaTableSpacingAtStart`, `AddParaSpacingToTableCells`, `AddParaLineSpacingToTableCells` | `true` uses native spacing at supported page, column and story starts (first flag) or cell bottoms (others). | `false`. |
| `UseFormerLineSpacing`, `PropLineSpacingShrinksFirstLine` | `false` and `true`, respectively, use native proportional spacing. | Opposite values. |
| `IgnoreTabsAndBlanksForLineCalculation` | Inactive with uniform Latin metrics in ordinary text or without affected whitespace. Authored breaks separate checks. | Affected inline objects or opaque content. Whitespace and formatting stay editable. |
| `IgnoreHiddenCharsForLineCalculation` | `true` uses native hidden text on ordinary mixed lines. Either value works when hidden metrics fit the visible line or match a blank line. | Other metrics or fully hidden paragraphs. |
| `TabsRelativeToIndent`, `AlignTabStopPosition` | `TabsRelativeToIndent` supplies a legacy custom origin when no ODF paragraph default specifies one. `AlignTabStopPosition=true` uses Word's tab layout for centered or right-aligned paragraphs. | `AlignTabStopPosition=false`. |
| `IgnoreFirstLineIndentInNumbering` | `true` ignores first-line offsets on numbered lines. Writer defaults to `true` without either this flag or `ConsiderTextWrapOnObjPos`. | |
| `ApplyParagraphMarkFormatToNumbering`, `DoNotResetParaAttrsForNumFont` | `true` on the first flag lets paragraph marks format numbering. `false` on the second uses native label formatting. | Mark conflicts with the first flag off or paragraph-decoration inheritance. |
| `ListLabelAlignmentIgnoresDirection` | `false` mirrors alignment with direction. `true` or omission in recognized older producer files keeps physical alignment. | Mixed directions within one level use editable relative alignment. |
| `MinRowHeightInclBorder` | Inactive on automatic rows. `true` uses native fixed or minimum sizing with supported borders. | Affected `false` rows or incompatible adjacent borders. Heights, padding and borders stay editable. |
| `AdjustTableLineHeightsToGridHeight` | Snaps table line heights to the grid. | |
| `CollapseEmptyCellPara` | `true` collapses a trailing empty cell paragraph after nested content. | `false`. |
| `TableRowKeep` | `true` uses native row keeps in ordinary body tables. | First-paragraph keeps in the first cell with `false`, nested tables, cell sections or secondary stories. Paragraph keeps survive. |
| `InvertBorderSpacing` | `false` or omission adds side borders, padding and supported shadows to paragraph indents. `true` keeps authored indents. Cell borders are independent. | |
| `DropCapPunctuation` | Inactive without drop caps. | Drop caps. Text survives. |
| `UseOldPrinterMetrics`, `OutlineLevelYieldsNumbering` | Accept either Boolean. Pinned Writer ignores both. | |

### Printing and refresh

| Setting | DOCX behavior | Cases requiring loss permission |
| --- | --- | --- |
| `GutterAtTop` | Moves gutters to the top. Omitted widths are zero. | |
| `PrinterIndependentLayout` | `disabled` uses printer metrics. `high-resolution` uses device independence. | `low-resolution` uses device independence and warns about virtual-printer resolution. |
| Printer defaults | Empty `PrinterName`, `PrinterSetup`, `PrintFaxName`. Enabled `AllowPrintJobCancel`, `PrintTables`, `PrintLeftPages`, `PrintRightPages`. Disabled `PrinterPaperFromSetup`, `PrintPaperFromSetup`, `PrintReversed`, `PrintProspect`, `PrintProspectRTL`. | Other values. |
| `PrintDrawings`, `PrintGraphics` | The later alias wins. `true` uses native printing. | `false` keeps objects editable. |
| `PrintAnnotationMode` | Modes 0–3 are inactive without comments. | Other short values or source comments. Word's markup preferences apply. Supported comments stay editable. |
| `PrintHiddenText` | `false` uses Word's default. Hidden content stays editable where supported. | `true` with hidden-text styles or fields. |
| `PrintEmptyPages` | `true` uses native printing, including authored blanks. | `false` with numbering restarts or left/right-only layouts that insert blanks. |
| `PrintBlackFonts`, `PrintControls`, `PrintTextPlaceholder` | Default to `false`, `true`, `false`. | Forced black printing, form controls and placeholders. Opposite control or placeholder flags need permission when that content occurs. |
| `ContinuousEndnotes` | `true` uses continuous flow. | `false` with endnotes. Notes stay editable. |
| `FieldAutoUpdate` | [Field refresh](#fields-properties-and-indexes) | |
| `ChartAutoUpdate`, `LinkUpdateMode` | Chart refresh applies to charts. Link modes 0–3 are accepted. Pinned Writer uses its profile's link policy. | Writer charts or linked sections. Supported previews and section caches survive. |

### Drawing layout

| Setting | DOCX behavior | Cases requiring loss permission |
| --- | --- | --- |
| Floating frames | Legacy modes shift the anchor origin. Mode 15 uses the original. | Offset mismatches, negative paragraph-relative offsets on wrapped drawings in mode 15, and vertical-offset conflicts beside wrapped frames or tables. |
| `UseFormerObjectPositioning` | `false` uses modern spacing. Writer defaults to legacy positioning. | Legacy positioning for floating drawings measured from paragraph tops or middles. |
| `ConsiderTextWrapOnObjPos` | Inactive for inline or unbounded wrap-through placement. Top-level body tables use native placement for flow-constrained paragraph-relative drawings with the flag off or with wrap-through. | Combinations beyond the cell alignment rule below. |
| `ForceTopAlignmentInCellWithFloatingAnchor` | With wrap influence, mode 14 keeps alignment for confined paragraph-relative drawings in aligned body cells with square wrapping or, with `true`, wrap-through. | Outside overlaps, incompatible combinations and mode 15 conflicts. Authored cell alignment survives. |
| `UseFormerTextWrapping`, `SurroundTextWrapSmall` | The second flag applies only to floating dynamic wrap. `style:wrap-dynamic-threshold` takes a nonnegative length with `style:wrap="dynamic"`. | For `UseFormerTextWrapping=true`, floating drawings with text wrap use native wrapping. Floating dynamic wrap uses two-sided square wrapping. See [picture wrapping](#pictures). |
| `MsWordCompMinLineHeightByFly` | Inactive without inline drawings. Element anchors override graphic styles. | Possible inline drawings use native line height. |
| `ClipAsCharacterAnchoredWriterFlyFrames`, `ClippedPictures` | Clipping is inactive for supported still images and inline pictures. Native image dimensions survive. | Enabled clipping with possible inline frames preserves authored widths. Possible floating animations or placeholders. |
| `DoNotCaptureDrawObjsOnPage` | Inactive for inline and page anchors. Omission enables capture with declared `ConsiderTextWrapOnObjPos` or in LibreOffice files without configuration. Other Writer configurations default to unbounded placement. | Capture after edits, unconstrained character-relative origins, flow-constrained page positions and unbounded mode 15 cell anchors. |
| `DisableOffPagePositioning` | `true` keeps free wrap-through body offsets even with page capture. Other wraps follow their capture policy. | Unqualified story anchors, flow constraints, unconstrained character origins and unbounded mode 15 cell anchors. |
| `BackgroundParaOverDrawings` | `true` matches Word shading in paragraphs and cells over behind-text drawings. | `false` or omission when both occur. Table or row fills supplied to cells over these drawings. |
| `SubtractFlysAnchoredAtFlys`, `PaintHellOverHeaderFooter` | Lossy output keeps content editable with Word paint order. | Declared clipping on floating frames or frames outside ordinary inline body content. Behind-text body drawings with populated active headers or footers on either paint setting. |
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

Named parents resolve within their family. Automatic styles and aliases resolve in their
declaring part, with font aliases falling back from content.xml to styles.xml. Missing
references, duplicates and inheritance cycles fail.

Named paragraph next styles allow forward references, cycles and self-links. Omission
continues the same style. Automatic paragraphs use the common parent's link. Explicit
automatic or nonparagraph links need loss permission. Named paragraphs keep parent links
and inherited vertical margins, subject to explicit resets and local automatic margins.
Most other properties resolve during conversion.

Word style names use 1–253 UTF-16 units and exclude surrounding whitespace, tabs,
carriage returns and ASCII commas. Invalid names and exact duplicate named paragraph
labels need loss permission. The matching source key or first declaration keeps its label.
Generated names fit the same limits and preserve bindings. Table captions keep authored names.

Word uses native identities for canonical Writer `Heading`, `List`, `Caption`
and `Index`. Qualified `Text body` based on `Standard` maps to `Body Text` for
paragraphs, next-style links and named TOC selections. Conflicting names,
contextual spacing, automatic children and ambiguous declaration order need
loss permission. Empty canonical `Standard` maps to `Normal` with qualified
default geometry and no competing style name or TOC. A zero-margin paragraph
default can set 100% line spacing on ordinary body paragraphs bound to `Normal`.

With loss permission, Writer 26.8 documents with explicit ordinary built-in
defaults, matching Heading and Body Text parents and an unused unnumbered
outline make Heading 1–9, Title, Subtitle, Quotations, First Line Indent and
Text Body Indent available for new edits. The document-wide policy remains
diagnosed and competing names keep their roles.

| Writer style | Editable formatting in qualified cases |
| --- | --- |
| Heading 1–9, Title and Subtitle | These inherit the Heading face and retain levels, local sizes and spacing. Applied headings without visible numbering and centered titles and subtitles inherit the Western face in unstyled text. Explicit faces stay local. |
| Quotations | Inherits Normal typography with a native parent and keeps equal side insets and local spacing. Applied quotations without local run formatting inherit the Western face and absolute size in unstyled body text. Explicit spans, indents and spacing stay local. |
| First Line Indent and Text Body Indent | With native parents, Body Text First Indent and Body Text Indent keep first-line and leading indents and inherit Body Text typography and spacing. Writer can retain initial vertical margins after editing Body Text margins and reopening. An applied Text body indent with no local run formatting inherits the Western face in unstyled text. Explicit and other-script runs stay local. |
| Hanging Indent and Preformatted Text | Existing Hanging Indent paragraphs follow edits to one absolute unled left stop beyond the leading indent. Preformatted Text follows the named Western face after reopening. Explicit span and script-specific faces stay separate. |
| Standard or its immediate bold-only automatic child | Inherit the Western face, absolute complex-script size in unstyled runs and pair kerning enabled by Standard through Normal. Explicit inline faces and complex-script formatting stay local. Ordinary Standard also inherits the East Asian face in unstyled runs and keeps script-specific sizes. Writer can retain the original East Asian face and Latin size for Han typed within a Latin run. |
| Caption | Follows parent Western face edits on existing and newly styled paragraphs. Explicit and script-specific faces, margins and line-number suppression survive. |
| List and Numbering 123 | List follows the Body Text Western face at first use and in existing unnumbered text. So do first-level decimal Numbering 123 paragraphs whose automatic style adds only the numbering rule. Local and script-specific faces stay independent. |

Faces and direct script-specific names carry roman, swiss, modern, script, decorative and
fixed or variable pitch hints. Direct hints need a name on the same element. Matching
names merge complementary hints. Conflicts preserve the first native hint or alias with
loss permission. System-family selection also needs permission. Exact simple Writer
content duplicates without content-style font bindings share one warning. A named paragraph's
Asian or complex-script system hint shares the face warning if alias, family and pitch match.
Embedded fonts can supply blank or omitted families. Otherwise direct or inherited selection
needs loss permission.

Embedded static TrueType and CFF OpenType keep bytes, aliases, permissions, subsets and
regular/bold/italic/bold-italic bindings. Fonts supply missing family names, linking flags
and character maps. Explicit descriptors must agree. Bounds and checksums are validated
without decoding glyphs. Unused assets stay unbound. Identical alternatives share a binding.
Competing files keep a selection warning. Variable/CFF2 fonts, collections, web fonts,
unsupported descriptors and fonts without a Unicode family or Unicode/symbol map are
omitted. Editors can rewrite fonts on save.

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

`style:auto-text-indent` uses one character for Japanese and Korean first lines,
two for other supported languages. Resets restore inherited or explicit lengths.
Requires absent Writer configuration or `AutoFirstLineIndentDisregardLineSpace=true`.
False or omitted in a present configuration uses line spacing. That mode, independently
styled runs, opaque leading content, numbered starts and drawing labels need loss permission.

Left decimal line numbers support intervals of 1–100 (default 5), positive offsets
up to 22 inches, continuous or per-page counts and a named character style.
`text:number-lines` inherits and resets inclusion. Word treats zero offset as automatic.
Lossy conversion uses one twip for offsets rounding to zero and disables numbering when
the offset is missing, as in Writer. Loss permission also covers local `text:line-number`
restarts in explicitly enabled groups, disabled configurations, other margins or formats,
omitted empty lines, counted text boxes, separators and native role collisions.

Qualified single sections keep dormant intervals and offsets. Clear Normal's suppression
to resume. Caption and Index remain excluded. Writer 26.8 uses the document paragraph default's
Western face, absolute size and text color with a positive offset and empty named Line
numbering style, or when resuming an implicit dormant style. Other disabled profiles
resume with native defaults. Section changes can alter pagination and empty-paragraph counts
across editors.

#### Hyphenation

Automatic hyphenation inherits by paragraph and story. Resets, unused styles and unselected
or generated paragraphs are inactive. Writer defaults can apply to inactive paragraphs
and labels. Lossy conversion drops active conflicts and keeps links, text and native
hyphenation. Dictionaries determine breaks.

| Property | Supported values |
| --- | --- |
| `fo:hyphenation-ladder-count` | `no-limit` (default) or 1–65,535 consecutive lines. |
| `loext:hyphenation-no-caps` | Allow (default) or skip all-capital words. |
| `loext:hyphenation-zone` | `no-limit` or omission maps to native zero (Word uses 360 twips and omits it on reexport). Positive zones of 1–31,680 twips need mode 12 or 14. |
| Keeping in Word mode 15 | `fo:hyphenation-keep="auto"`, single-column `page` and `loext:hyphenation-keep-type="column"` move the word. `loext:hyphenation-keep-line="false"` moves the line. Writer uses column keeping and moves the line by default. |

Loss permission covers character, table and list-label policies, unmapped limits,
`HyphenateURLs` in either setting with active hyphenation, and multicolumn page keeping.
Keeping then overrides positive zones, disabled external leading and enabled page-start spacing.

#### Tabs

Custom sets replace inherited stops, including empty resets. They default to the leading
indent and allow up to 64 records including clears within ±22 inches after resolution.
Only paragraph defaults set the outer-margin origin (`text:relative-tab-stop-position`)
and global interval (`style:tab-stop-distance`). ODF 1.4 position overrides the legacy flag
with a warning on conflict. Default graphic `loext:tab-stop-distance="0"` uses the global
interval for drawing labels.

| Editable stops | Style and layout requirements |
| --- | --- |
| Unindented LTR body | Unled or dot-led left, center and right stops stay editable through their owner, immediate named child or plain named chain. Explicit outer-margin origin adds hyphen, underscore and middle-dot leaders. |
| Indented body, outer-margin stops | Positive leading indent on the non-root owner or immediate non-root named parent. Descendants may set bold, italic or opaque color. Emphasis resets stay local. Right and first-line indents remain editable in complete groups. Nonnegative overrides need three positive inherited indents. Hanging indents, other partial overrides and replacements stay direct. |
| Footnote and endnote continuations | Three positive indents with an unled outer-margin left stop and optional centered dot-led stop. Up to two plain named styles connect owners, or three in existing notes with paired stops. If both fit, the tab owner can set a positive trailing indent and a separate ancestor can own leading and first-line indents. Return in new notes passes stops and indents to ordinary repeating successors with or without local properties. |

Immediate note children can set bold, italic or opaque color. They can set all three
in plain Latin text without ancestor emphasis. With paired stops in existing notes,
children can instead set positive or explicit zero first-line and trailing indents,
alone or together. The first stop must follow the line start. Trailing overrides need
both stops inside the single-column text area. Centered text near that edge can shift
across editors.

Without a line grid, an immediate child can combine exact or minimum height with a
positive first-line or trailing indent if both stops fit. Both positive indents also stay
editable together in Writer. Inline formatting and zero indents with local height stay direct.

Decimal tabs need authored `.` and explicit `en-US` on the style path. Word uses the host
separator for tabs and `decimalSymbol` for fields. Explicit dot, hyphen, underscore and
middle-dot leaders override line style. Single solid, dotted and dashed lines map to native leaders.
[Host separator](https://support.microsoft.com/en-gb/word/use-decimal-tabs-to-line-up-numbers-with-decimal-points) ·
[DOCX `decimalSymbol`](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.decimalsymbol)

Other delimiters, leader patterns, double lines, colors, widths or placements, cell-default
intervals, positive extension values, active zero intervals and shifted indent-relative grids
need loss permission. So do `TabOverflow` on custom stops and `TabOverMargin` or
`TabOverSpacing` on all stops, including after edits. Tabs, stops and interval survive.

#### Language and text metrics

| Property | Conversion and limits |
| --- | --- |
| East Asian punctuation | `text-autospace` (`none`/`ideograph-alpha`), `style:line-break` (`normal`/`strict`) and `style:punctuation-wrap` (`simple`/`hanging`) inherit and reset independently. Punctuation depends on language. Pinned Writer ignores the DOCX off flags for autospace and strict breaks and reverses the hanging flag. |
| Languages and scripts | Latin, East Asian and complex-script fonts and languages inherit separately. Full RFC tags win. Numbering needs complete locales. Country or script alone needs loss permission. Writer's default graphic style inherits the containing language with language and country `none` and no script or full tag. |
| Font size and weight | Named paragraph, character and cell styles resolve relative sizes and offsets against the script parent or family default (12 pt fallback). Half-point sizes, normal/bold at 400/700. Invalid weights fail. Word uses separate complex-script size (initially 12 pt), weight and slant, and East Asian runs and styles. Unmapped scalars follow the preceding script (initially Latin). |
| Kerning and letter spacing | Inherit separately. Normal spacing resets to zero. Lengths round to twips within ±22 inches. Pixels need loss permission. Pinned Writer kerns at any nonzero native threshold. |
| `style:text-position` | Offset and height inherit together. Bare `super`/`sub` uses auto alignment and size. Numeric offsets use unscaled script height. Default height is 58% off baseline and 100% on it. Explicit height with auto alignment rises 33% or drops 8%. Round once to half-points. Outside ±22 inches or 1–1638 pt fails. Relative placement needs a bound definition and compatible bound numbering labels. |
| `style:use-window-font-color` | Selects automatic color. Local RGB overrides inherited automatic color. A local selector outranks both. False restores bound RGB or default black. |

Disabling single-word expansion needs a centered named paragraph style without local
final-line alignment or loss permission. Script overrides and Latin fallback for labels
and note marks with incompatible mixed-script metrics need loss permission, as do other
numeric weights, oblique, font lists (first family survives), relative values in automatic/default
styles, list-level relative sizes and relative sizing with nonzero offset (size survives).
Defaults are Liberation Serif 12 pt, black, ordinary text and zero paragraph spacing.
[ODF script classification](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-style_script-type)

#### Direction and paragraph spacing

Horizontal LTR/RTL inherit and reset (`page` selects LTR). Logical alignment follows
direction. Physical edges stay fixed. Vertical/sideways writing, automatic direction
and RTL layout objects need loss permission.

Live body profiles require a master-style group and no paragraph default for the property.
They ordinarily use a named owner and immediate named child.

| Property | Editable inheritance |
| --- | --- |
| Center or physical right | Unindented LTR, plain children. Explicit LTR allows positive side margins when the first line starts at or right of the body's left edge. Plain named chains inherit alignment and indents. Center inherits direction. Right keeps it explicit. |
| Center or physical right with local spacing | Unindented explicit LTR owner. Plain child or named child with positive vertical margins and contextual spacing off. Right needs a separate named physical-left reset. Center needs an unoverridden named alignment. |
| Justify or physical-left reset | Ordinary unindented LTR and plain children. Resets need a qualified physical-right ancestor through plain named styles. |
| Logical start or end | Unindented plain named styles inherit alignment and explicit LTR/RTL direction. A terminal automatic style keeps explicit direction with both vertical margins set and contextual spacing off. |
| `fo:keep-with-next` | Enabled on the owner. Plain named children can inherit through one plain named intermediate when the owner has no descendant override. |
| `fo:keep-together` | Enabled on the owner with fixed line height and widow control disabled. Plain named children can inherit through one plain named intermediate. Descendant overrides block inheritance of the qualified properties. |
| Both pagination flags | One qualifying owner or two adjacent owners pass both flags through a plain named chain. With adjacent owners, each supplies one flag. A named intermediate that adds only a positive left indent keeps it editable alongside the flags. A plain named child keeps those links when applied later. |
| Side and first-line indents | Eligible named body styles, top-margin-only automatic children and plain named descendants in master-style groups, including eligible cells. Automatic children with both vertical margins can follow indirect named chains. Local values can be zero or parent-equal. |

With both flags and a positive left indent on the ancestor path, a named child can own
signed side indents and a fixed first-line or hanging indent. Explicit zero and
parent-equal values remain local.
The child can also own both nonnegative paragraph margins and explicit contextual
spacing, with or without local indents. Authored proportional heights from 50% through
100%, proportions that round above 100%, and positive exact or minimum line heights
stay editable without competing leading.

On the qualifying Writer path, plain body text and face-only spans inherit Western size
from an explicit size owner or a plain Writer default mapped to native Normal. A sibling
can use contextual spacing under this default mapping when no authored style claims
Normal. Ordinary paragraphs using the contextual Writer default, including face-only
spans, inherit its size. Direct sizes remain local.

For font-relative automatic first-line geometry, an ordinary Latin paragraph can
follow an explicit Western size on a qualifying root style or through up to two plain
named descendants. The DOCX stores the indent in character units. Explicit font sizes
and fixed indent resets keep their own formatting. Applying a named style to existing
DOCX text leaves any direct run size in place. Word and Writer can calculate different
first-line positions when a paragraph has a local run size. Writer reopens the
character-unit indent with its automatic-indent switch off.

Cell indents need top-level fixed-width body tables matching their columns, with
nonnegative left and zero right insets. Single columns allow left or center. Multiple
positive absolute-width columns allow center, or left/right within single-column body flow.
Cell paragraph or text fallback, repeats, headers, merges, explicit row heights and
vertical center/bottom alignment keep indents direct.

Ancestor settings and descendant overrides stay direct. Top, middle and baseline character
alignment inherit through named styles with automatic child overrides. Bottom or explicit
automatic keeps inherited alignment with loss permission.

Widow and orphan counts inherit separately. Both at two enable control. Both at zero or
one disable it. Other pairs keep inherited control with loss permission. Contextual
spacing suppresses adjoining margins when enabled in both paragraphs with the same named
style or parent. Local margins, explicit resets and automatic run and mark formatting win.
Conditional styles are unsupported.

Normal, proportional, fixed and minimum heights inherit. Local `fo:line-height` overrides
minima and extra leading. Explicit heights stay direct. Word can drop parent-equal alignment,
Keep With Next or heights on save.

| Height | Editable inheritance |
| --- | --- |
| Fixed and proportional in body paragraphs | Eligible named styles and top-margin-only automatic children keep fixed, 50–100% and above-single heights. Automatic children setting only both vertical margins keep fixed height, plus above-single heights with `style:contextual-spacing="false"`. |
| Fixed through named descendants | Plain named descendants in master-style groups qualify in ordinary body paragraphs and on later application, including paired vertical margins with contextual spacing off. |
| Fixed in cells | Eligible fixed-width cells in one section without a line grid. Direct named owners, plain named children and immediate named children with positive top margin, zero bottom margin and contextual spacing off qualify. Writer keeps one intermediate's height override or reset editable alongside the owner's height and child's top margin. Local overrides and resets stay direct. Direct height and contextual spacing mask edits in automatic-width cells. |
| Minimum | Direct named styles in ordinary single-section body paragraphs without a line grid. Master-style groups also qualify plain children one or two links away, including the editable intermediate. Named children qualify in ordinary paragraphs of active auto-height default headers/footers without a separate body gap. |
| Fixed in drawings | Fixed run-through frames need explicit paragraph-relative offsets. Automatic children setting only both vertical margins and contextual spacing off qualify there and in fixed bottom-to-baseline inline frames in ordinary paragraphs with normal line spacing and zero outer margins and offsets. Top-to-baseline uses an unraised Word run with four explicitly zero outer margins. |

Proportions round to 1/240 line and lengths to twips. Nonpositive or unrepresentable
heights fail with `FormatLimit`. Standalone zero `style:line-spacing` resets to normal.
Other extra leading, nonzero pixels, font-independent spacing and combined minimum height
and extra leading need loss permission. Writer can clamp percentages below 50%.

Word measures blank paragraphs and final empty lines by the paragraph mark. Differences
from Writer font defaults or break formatting, including differently styled whitespace,
need loss permission. So do joins across source sections or differing paragraph properties.
Breaks, whitespace, formatting and hidden marks stay editable.

### Links and bookmarks

Links keep labels, formatting, whitespace, tooltips, target frames and supported on-request,
new and replace behavior. Repeated targets share relationships. Relative links leaving the
source package rebase to the target package. Targets stay unopened. Word’s Hyperlink style
carries opaque color and a single underline for ordinary Writer body links that declare
Internet Link. Explicit span paint stays separate.

Point and range bookmarks support forward links and overlapping or cross-paragraph ranges
within one story. Safe ASCII names up to 40 characters survive. Other names and collisions
are renamed deterministically. Internal links update, external deep links need the converted
name, and self-links target the document start. Duplicate or unbalanced identities fail.

Unmapped package, object or heading fragments, XML-ID/RDF semantics, named anchors,
automatic activation and visited styles keep labels with loss permission. Tooltips over
260 characters and frame names over 255 are omitted with warnings.

## Lists, headings and tables

### Lists

Numbering retains nine levels, headers, multi-paragraph items, continuation,
starts and restarts. The first direct paragraph advances the counter. Sublists
keep implicit ancestors. Explicit continuation overrides the flag across gaps.
Named and automatic scopes, inherited levels and declaring-part font aliases
survive. Active levels above nine and out-of-range counters fail. Extra
definitions and names beyond 253 UTF-16 units need loss permission.
Shortening preserves character boundaries, bindings, counters and commas.

Labels include decimals, repeated Latin letters (a…z, aa, bb…), Roman numerals,
suppression and Unicode bullets. Modern alignment keeps indents, margins, tabs, separators
and fonts. Legacy alignment keeps minimum distance. Mixed-direction physical
alignment and first-line offsets with reserved label space need loss permission.

Separators survive visible labels and, with `NoNumberingShowFollowBy`, empty
labels and their tabs. `TabAtLeftIndentForParagraphsInList=true` enables the
hanging indent and list stop. Later stops need loss permission when Word mode 15
uses an indent Writer skips. With the indent stop off, body tabs between a stop
inside the indent and a later list stop also need loss permission. Authored tabs
remain editable.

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
With loss permission, a dormant canonical Writer 26.8 Heading 10 keeps its named
formatting at the body-text outline level. Input with direct or inherited use of that style
or an active heading above nine fails. Extra definitions need loss permission.
Heading IDs, conditional styles and broader heading references remain outside the profile.

### Tables

- **Structure.** Tables preserve rectangular merges, unmerged repeats, nesting,
  paragraphs and lists in up to 63 columns. Out-of-grid or overlapping merges,
  missing covered cells and vertical merges in repeated rows fail. Missing trailing
  cells become empty. Duplicate XML identities warn and bind to the first.
- **Styles.** Cells resolve parent, row, column and family properties and resets.
  Paragraphs and spans can override cell text. Table-style identities survive, names
  become captions, and row, column and cell styles store resolved properties.
- **Layout.** Keep physical widths, alignment on both axes, indents, heights, splitting,
  leading contiguous headers, fills, padding and basic borders. Fixed widths support
  weights. Fixed and minimum heights inherit independently, and optimal rows grow
  from their minima. Heights max out at 31,680 twips, with fixed heights rounding to
  at least one twip. Direct paragraphs in left-aligned fixed-width body tables preserve
  editable named absolute tabs and inherited indents when stops fit the cell. Centered tables
  qualify when multiple absolute columns fit the body. An immediate child can keep local
  bold, italic or opaque text color with inherited stops and indents.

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

Word 2010 and later edits square and round-corner rectangles, full circles and
ellipses, straight lines and enhanced rectangles. Enhanced rectangles need full
rectangular paths and text areas with standard connection sites. Writer literal
view boxes and imported width and height guides qualify.
[Shape anchoring and wrapping](#pictures)

| Feature | Preserved properties |
| --- | --- |
| Groups | Nested order, geometry, names, alternative text and embedded pictures. |
| Labels | Paragraphs, supported styles, spans, links, spaces, tabs and line breaks. |
| Appearance | Solid fills and strokes, opacity, widths, supported shadows and text insets. The `lr-tb` graphic default uses native orientation. |

Other writing modes, drawing overrides, empty or collapsed groups, independent
child anchors, group effects, transforms and unlisted contours need loss permission.

Grouped connectors keep straight routes, up to five orthogonal segments or one to
four open cubics within 0.02 mm per control-point axis of a DrawingML preset. Ends
attach at sibling rectangle side midpoints. Explicit sides allow two twips per axis
of Writer rounding. Inferred sides need a unique match within 0.01 mm per axis.
Word reroutes on edit. Writer import can lose attachments.

With loss permission, unqualified ends or distances keep saved routes and qualifying
sites. Standalone connectors become lines and qualified single open paths become
freeforms, including nonpreset cubics. Both lose routing and attachments. Inline
paths can infer missing starts from the saved baseline when end displacement agrees.
Two rectangle sites in one paragraph can establish a common translation for floating
paths with fixed paragraph offsets. Square-wrapped paths can overhang fixed-margin,
single-column pages horizontally. Unsupported routes warn and are omitted.

Frames keep fixed width, fixed or content-sized height, inline or floating placement,
solid backgrounds, uniform borders and padding. Fixed frames can join groups. Stories
keep supported paragraphs, lists, tables, links and inline pictures.

| Frame feature | Supported behavior and limits |
| --- | --- |
| Direct pictures | With loss permission, a fixed run-through frame with known insets keeps edge, content-area or horizontal-margin offsets. A visible uniform border supplies stroke width. Pictures on the frame's side of body text share a resizable group with native stacking. Explicit paragraph offsets keep separate layers anchored when the frame moves. Other floating pictures become inline, in separate paragraphs if standalone. |
| Width | Word sizes unbounded nonwrapping frames in a single-column body from available width and font metrics. Lossy sizing keeps content editable. Fixed-width frames wrap nonwrapping text. Variable width bounds, tables or manual breaks in automatic-width frames, and `FrameAutowidthWithMorePara` warn. That setting gives multiparagraph frames container width. |
| Sizing bounds | Equal positive bounds can fix width or height. Automatic height needs room for text and padding. With loss permission, caps drop and positive minima set initial heights. |
| Chains | Named fixed-size floating frames form editable chains within the body or a single header or footer. A continuation can use an empty paragraph. With loss permission, unmapped chains keep separate stories and repeated links bind the first expanded copy. Nested text boxes also require loss permission. |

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

Pages keep dimensions, margins, orientation, vertical alignment and supported
numbering. Explicit default layout wins. The first-block master or Writer's last
`Standard` supplies initial pages and stories. Nonempty `style:display-name`
overrides `style:name`. Paragraph and table masters start pages, including
repeats. Cell masters are inactive.

Numbering restarts need page starts. `auto` clears inherited breaks and restarts
and permits both `fo:break-before` and `fo:break-after`. Geometry changes, masters,
restarts and table boundaries use section controls. Ordinary page breaks keep the
section. Later master-bound restarts use odd/even sections with parity pages,
shared stories and margins.

Named Page Before stays editable through a plain child, including `auto` resets, in
single-column grid-free body flow. Visible, unprotected sections sharing geometry
support one chain up to three levels or independent two-level chains. Two chains
sharing an owner, or three or more chains, each need an active break. A later break
from the same owner can keep the first paragraph's break dormant. Incompatible
descendants, other nesting or stories, tables, headings, section-entry controls,
active break-after, column breaks, masters and restarts use direct breaks or sections.

- Horizontal grids need compatible metrics, explicit base height and zero ruby
  height. Turning off snapping clears inherited and cached flags. Centering,
  ruby baselines, visible or printed rules, and snapping exact, non-100%
  proportional or above-pitch minimum spacing need loss permission. Native
  margins, spacing and pitch survive. `MsWordCompGridMetrics=false` also affects
  CJK metrics outside grids. Ordinary body paragraphs on compatible grids inherit
  snapping through an immediate child or one plain intermediate. Unindented
  left-aligned children can independently set positive vertical margins with contextual spacing
  off. Word can drop parent-equal child settings on save.
- `TreatSingleColumnBreakAsPageBreak=true` keeps qualified later paragraph breaks
  live, starting a page in one column and advancing a column after widening.
  `false` or omission keeps them dormant. Leading breaks, body-boundary break-after
  and breaks before tables need loss permission. Supported multicolumn breaks stay native.
- `text:page-sequence` keeps blank pages, masters, ordered page-anchored drawings and
  named-frame links. Flowing body blocks are incompatible. Unsupported anchors
  and drawings need loss permission.

#### Margins, gutters and borders

Mirroring swaps side margins and gutters on even pages. With warnings, mixed
policies use the first and mirrored top gutters fold into the top margin. Separate
DOCX gutters keep body area and columns. `style:margin-gutter` and `loext:margin-gutter`
inherit page defaults and reset at zero. `GutterAtTop` overrides the writing direction's
binding side. Gutters must be nonnegative and fit the binding margin. Geometry obeys
22-inch/twip limits. Negative margins warn and reset to zero. Unsupported flow needs
loss permission.

Body insets include stroke widths and padding. Solid, dashed, dotted and
[supported double borders](#character-and-paragraph-formatting) stay editable.
Word uses one offset origin, either text padding or page margins. Incompatible offsets
and unequal mirrored horizontal insets need loss permission. Exact body insets
survive. Editable black lower-right shadows need equal offsets matching each
stroke within half a twip. Other shadows need loss permission. A single unblurred
shadow keeps its insets when omitted.

#### Columns, sections and protection

Named sections become bookmarks with live region links. Sections use equal columns and
gaps or positive weighted columns with adjacent indents. Unstyled nested sections
use one column and then restore enclosing columns. Continuous and page boundaries
attach to a paragraph or one-twip carrier after a table. Final columns can restore
directly. OOXML allows 32,767 columns and Word supports 45. Unequal columns store
count and fixed widths. Margin or gutter edits can resize them differently.
[Word's explicit count requirement](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/ef7027d4-e05d-473b-8777-dcc2aee91935).

With loss permission, active separators become centered black rules between
occupied columns. Width, pattern, position and extent can differ, especially in
asymmetric layouts. Disabled or zero-size separators stay off. Column breaks
override separator changes.

Password-free protection retains body defaults, nested exceptions and adjacent
or terminal locks across text, lists, tables and supported column boundaries.
Word can split nested ranges into editable fragments. Keys, empty ranges, and
cell, secondary-story or history protection need loss permission.

Different automatic masters, side-only pages, outer indents, unbalanced columns,
conditional, hidden or linked sections, cell column/page changes and incompatible
boundaries need loss permission. Cached text stays editable and links stay
unopened. Invalid, cyclic or missing references and unrepresentable geometry fail.

#### Page backgrounds

Opaque full-page fills become editable page color. Master-linked automatic
drawing-page fills override local fills, warning on conflict. `transparent`,
drawing `none`, zero opacity and empty background images without local fills
clear the page. LibreOffice inputs or `PrintPageBackground` can fall back to
default paragraph shading.

With loss permission, an explicit translucent full-page solid drawing fill
blends against white when it is the only background. Other translucency uses solid color. Mixed colors,
border-clipped fills, unqualified linked styles and nonempty images need loss
permission. `PrintPageBackground` is inactive without paint. Otherwise it needs
loss permission and Word applies its preference.

### Headers and footers

Ordinary, left and first stories preserve links, images, paragraphs, lists, tables,
headings and navigation with part-local styles and separate heading counters.
Missing variants fall back to ordinary. Absent or disabled stories clear inheritance,
with disabled content kept in unused parts. Master changes govern first-page stories.
Continuous column sections inherit stories. In qualified Writer 26.8 ordinary headers
and footers with automatic height and no body gap, the matching named Header or Footer
style keeps its centered and right tab stops editable. A competing child style keeps
its direct tab layout.

Margins, borderless tables and one-twip carriers preserve fixed and minimum heights,
body gaps, indents and dynamic spacing. Story and body heights must be positive.
Nonzero outer margins, borders, backgrounds, padding, page or column controls,
notes and variable updates need loss permission. Automatic next masters require
matching stories.

### Footnotes and endnotes

Body notes keep editable references, cross-story links, separate parts and custom marks.
Decimal footnotes start at one at the page bottom and lower-Roman endnotes at one at
the document end. Footnotes can restart per page. LibreOffice `meta:generator` selects
a zero-based offset. Other inputs declare the first number. Repeats receive distinct
IDs and bodies. Custom marks leave counters unchanged.

Nondefault continuous Roman or decimal numbering without an active endnote needs loss
permission. A first insertion can use the authored section settings. Writer can drop
them if it saves the DOCX before that insertion.

`text:citation-body-style-name` styles references and `text:citation-style-name` styles
marks. A qualified named `text:default-style-name` creates paragraphs through Footnote
Text or Endnote Text, alongside distinct existing Writer note styles. Native name
conflicts or incompatible parent layouts retain native insertion behavior.

With loss permission, a noncontextual creation style can lead to a named contextual
style with positive margins above and below. The contextual style can repeat. It can
lead to an ordinary repeating style with zero top and positive bottom margin when
the creation style has zero bottom margin. Word follows named-style edits. Writer
can retain direct spacing from the second contextual paragraph or the last saved
terminal paragraph, then copy terminal spacing on Return. Citation size and endnote
pagination can differ.

A creation style or its ordinary repeating successor can inherit named script fonts,
languages, sizes and color when Latin and East Asian sizes match. A local complete
East Asian locale, East Asian or complex-script face, or absolute complex-script size can
remain independent. In left-to-right notes, Word can carry a typed locale to the next
paragraph and use the shared size for new Arabic text.
Direct note continuations keep an editable exact or minimum line height from a
named style that adds only that height. A plain named unnumbered continuation
can inherit either height through one plain named intermediate. A child can keep
a positive top margin and zero bottom margin with contextual spacing off directly
or, for minimum height, through that intermediate. The first, numbered paragraph
keeps its direct spacing. An ordinary repeating successor in a new note can inherit
minimum height under the same rules. With one inherited unled absolute left stop and
three inherited positive indents, it can also keep the local margins. See [Tabs](#tabs)
for tab and indent inheritance.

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

Body comments can span paragraphs and tables. Repeats get separate bodies and IDs.
Paragraphs and lists keep supported spans, links, bookmarks, fields and PNG/JPEG/SVG
pictures. Resolved formatting is fixed through native style edits. Threads require
plain bodies and a top-level paragraph or supported table-cell anchor.

| Form | Supported anchors |
| --- | --- |
| Resolved standalone | One unique anchor. Absent or false resolution stays open. |
| Same point | A named root with up to three immediate unnamed replies, all open or all resolved. |
| Enclosing reply | One reply encloses the named root's plain text range. |
| Shared edge | An open named root and reply share one edge. Direct plain text extends one range past the other. |
| Separate replies | Up to eight open named replies inside one open named root, or two named replies with exactly one resolved in Word mode 15. Direct plain text separates replies and fills both root-only edges. |
| Shared range | Two to eight replies. The root starts first or last. Ends follow opening order or its reverse. Two replies allow up to two direct text-only styled spans or a direct tab between plain text. Larger threads use plain text. |
| Table cell | Direct paragraph in an unmerged, nonrepeated cell of a top-level body table. Up to three same-point replies, first optionally named. Three shared-range replies at most use the order above and up to two direct text-only styled spans. Two replies allow two direct tabs at most. Three allow one direct tab, or one manual break in an all-open thread. Text surrounds controls, with plain text between two tabs. |

Replies name the root and share its resolution except in the two-reply profile
above or a plain four-reply range. Resolved body threads require a table-free
layout, ordinarily Word mode 15 with justified shrinking. The mixed four-reply
range also allows mode 14 without external leading, justified shrinking, lists,
regions, explicit page sequences or page-wide footnotes. Drawings, positive
hyphenation zones, deferred list tabs, page-start spacing and other reply or
resolution profiles need loss permission.

Authors and optional initials allow 255 and nine UTF-16 units. Missing authors are
empty. Optional dates require positive four-digit years and roll hour 24 to midnight
with the fraction and offset. Invalid values fail. Range names are unique per story.
Points can share names. Unmatched ends are ignored. Extra repeat starts become
points and extra ends warn and are omitted. Anchors in notes, headers, footers,
frames or comments, unmapped blocks, box geometry, initially open boxes and date
captions require loss permission.

Ordinary body paragraphs support these anchors in plain inline deletions. A
Writer helper at a historical start cannot have a live annotation or reference.

| Anchor | Supported deletion profile |
| --- | --- |
| Contained | One point or nonempty range strictly inside the deletion, or two distinct Writer points separated by text. |
| Contained range and point | A complete historical range starts at an obsolete Writer bookmark from an earlier annotation. Text separates it from one point on either side. |
| Crossing | A Writer helper starts a range in a once-used deletion. The end lies in the same live paragraph. Two ranges can share a surviving start with distinct ends. Two deletions can each hold a start if the first range ends before the second deletion. |
| Crossing with points | One crossing range and one or two distinct interior points separated by text in the same deletion. |

A crossing helper can sit between two direct text-only styled spans. The live start
can be direct or in an annotation-only span. A separate span can hold surviving text
before the direct end. Other boundary anchors and mixed deleted content require loss
permission. Acceptance drops contained comments and keeps crossing ranges. Rejection
restores contained anchors with the text and crossing starts by name.

A single interior Writer point in styled deleted text needs loss permission.
Word keeps one review action. Writer can split it and leave the point and some
text pending after acceptance. An interior range in a once-used deletion can
span up to four named text-only spans, including a start-only span. Its Writer
helper must be unused. Change recording needs loss permission. Removing the
pending comment and reopening in Writer can recreate a point and split the deletion.

## Tracked changes

Body and note insertions and paragraph deletions stay editable. Changed paragraph
marks preserve joins and breaks across paragraphs and repeated cells. Deletions
keep supported spans, links, fields and PNG/JPEG/SVG pictures. Authors are required.
Editors can add a caret paragraph to an empty story. [Author and date limits](#comments)

### Stacked changes

A once-used inline deletion can retain an earlier insertion in the same record.
Reject it to restore content and review the insertion separately.

| Location | Content retained |
| --- | --- |
| Body or surviving note | Plain text, complete bookmark ranges, named spans, direct web links and live bookmark links. One range can wrap one or two named spans in otherwise plain text. Mixed spans require nonblank text. One named note span can include explicit word spaces or one interior manual break. |
| Ordinary paragraph in an unmerged, unrepeated top-level body table cell | Plain text or up to two adjacent named spans of nonblank text. |

Other attachments need loss permission for omitted history.

With loss permission, a hyperlink containing only three revision markers keeps the
deleted link and both attributions when destinations and styles match. History can
contain plain text, spaces and sibling named spans. An interior deletion point can
have a live named span on each side and a direct tab or break between historical
runs. Word can split prior insertion review. After DOCX reopen, Writer can extend
a live link on acceptance, truncate destinations or flatten restored footnote styles.

A formatting record can keep an earlier insertion with a resolved prior text style.
Missing prior styles fail. A once-used inline deletion can preserve review of one
styled fragment between adjacent reviews with matching prior style, author and date.
Writer rejection restores text with the review pending. Other formatting attachments
need loss permission. An ordinary paragraph's character-format change restores prior
properties and can produce separate run and mark revisions.

### Structure and stories

- **Paragraphs.** A once-used leading deletion keeps two plain body paragraphs under
  one review. The first and empty join use the survivor's style. The second can
  differ in named alignment, left indent and spacing before. A named positive
  trailing indent can be the sole difference when the survivor's is zero. This also
  supports two independent interiors in a three-paragraph deletion. Longer deletions
  keep the same first and join style. Interiors may differ only in named positive side
  indents on sides where the survivor has zero. Leading indent qualifies in LTR text.
- **Moves.** One plain body paragraph can cross a neighbor. The source point and full
  destination share identity, text and attribution. Both paragraphs use Default or
  Writer Standard, up to 512 printable ASCII characters with single spaces, and an
  empty same-style join. An upward move can keep a separate insertion after surviving
  source text. Other moves keep supported changes with loss permission.
- **Rows.** Native changes need unmerged, unrepeated nonheader body rows, shared cell
  attribution and `loext:text-changes-only=false`. Deletion needs one plain deleted
  paragraph per cell. Insertion needs terminal U+200D in the first cell's insertion and
  at most one plain insertion per other cell. Other row changes keep supported text
  history with loss permission.
- **Numbered items.** A plain middle item in a top-level body list keeps decimal labels
  with a period if the item and empty join share styles and the change is at the next
  plain item. Rejection restores the counter through contiguous plain same-style items
  until a restart or list end, optionally through one explicit backward continuation
  into a matching root list. A qualified historical restart keeps separate review.
  Other restarts keep the surrounding counter. Nested lists, overlaps, unresolved
  continuations and incompatible changes need loss permission.
- **Page stories.** Ordinary paragraphs in visible default, first-page and even-page
  headers and footers retain local changes and marks. Word tracks document-wide, so
  conflicting story settings need loss permission.

### Anchors in deletions

Ordinary inline body deletions can keep static string getters in plain text and direct
named spans. A once-used deletion can bind contained bookmark points and ranges
across both forms, including nested and overlapping ranges. Word can expose an empty
pending range or keep a boundary point on acceptance. Dangling references, crossing
markers and other variable bindings need loss permission.

An ordinary surviving footnote or endnote can keep one inline deletion bookmark.
The range can enclose plain text or named text-only spans separated by nonblank
plain text. Repeated uses of the same style follow the same style edits. At one deletion edge it can also
include plain text around one named span. An edge range requires nonblank plain deleted
text beyond the opposite edge. Acceptance removes the range. Rejection restores it.

After rejection, the note and restored text can follow qualified named color and
opacity, including fully transparent or unspecified opacity. Paragraph paint can
come from the applied style or through plain named descendants of a paint owner.
The applied descendant can own one side indent, a fixed first-line indent, or both.
The applied style and its named parent can also own these indents separately.
The indents and ancestor paint remain independently editable. Direct run paint takes precedence.

With loss permission, a once-used inline body deletion keeps footnotes and endnotes
in plain text or direct named spans. One span can keep direct formatting around one
anchor with a separate reference style. Note references, bodies and text share one review.

| Restored note feature | Behavior |
| --- | --- |
| Lists and tables | Named lists, unnumbered continuations, restarts and up to nine inherited levels. Word restores tables with direct rows and unmerged text cells. Writer can drop the tables. |
| Text and fields | Two named-span levels, spaces, tabs, line breaks, direct HTTP(S) or retained bookmark links, live body bookmark text references and document-wide string getters. Word keeps direct surviving-note citations live. Writer can retain only the cache. Direct decimal page counts update with pagination. Word can save a provisional count. Unresolved references and formula displays use caches. |
| Pictures | Inline PNG, JPEG and SVG keep editable dimensions and note-local relationships. SVG can keep a following raster alternative. |
| Marks | Custom marks of one to ten UTF-16 units without whitespace or controls. Word can count pending automatic notes. Writer can lose custom marks on ODT reopen or keep them as separate DOCX text. Ambiguous historical placeholders use caches with loss permission. |

A plain deletion can keep one interior point comment and one static string getter in
either order. Word can retain the cache after a variable edit and rejection. Writer
can split the imported deletion into separate actions.

### Recording and fallback

`text:track-changes` defaults to true and markup defaults to shown. An empty
`RedlineProtectionKey` leaves tracking unlocked. A nonempty key keeps recording
without the lock under loss permission. [`ShowRedlineChanges`](#editing-view-and-saved-state)

Balance ranges within one story. Marks without scoped declarations are ignored. Crossing
repeats, overlapping marks, empty or unattached changes, unqualified formatting or mixed
and structural histories, secondary-story tracking and other comment anchors require loss
permission. [Supported comment profiles](#comments)

## Fields, properties and indexes

### Fields

Fields keep caches, lock fixed values and otherwise request recalculation.
Invalid flags, invalid typed values and markup in character-only fields fail.
Manual `FieldAutoUpdate` keeps body caches for bookmark text, simple variables,
sequences and sequence references. It is inactive without eligible fields.
Automatic editing refresh, secondary stories and manual refresh with live
pagination or metadata require loss permission.

| Source | Native mapping and limits |
| --- | --- |
| Pages | `PAGE` and `NUMPAGES` support numbering switches. Adjacent and adjusted pages use diagnosed caches. |
| Bookmark or note references | `REF`, `PAGEREF` and `NOTEREF` bind text, citation, page or direction, including forward targets. Missing targets and unsupported formats use diagnosed caches. |
| Date and time | `DATE` and `TIME` retain scoped Gregorian pictures, language and color. |
| Metadata | Built-ins or `DOCPROPERTY` keep fixed/live state and caches without requiring `meta.xml`. [Document properties](properties.md) |
| Simple string variable | A main-body literal `SET` binds display and getter `REF` fields through insertion and editing. |
| Static string user variable | `docVars` with cross-story `DOCVARIABLE` getters. |
| Sequence | `SEQ` supports ODF/OpenOffice increments, repeats and nonnegative resets in Arabic, Roman or Latin numbering. Bookmarks, `REF` and `PAGEREF` bind named value, page and direction. |

Page and reference fields support body and secondary stories, spans, links,
lists, cells and notes. Repeated identities warn and bind to the first copy.
Gregorian pictures cover two- or four-digit years, numeric or named months,
days, weekdays, hours, minutes, seconds and AM/PM. Typed values stay independent
of caches. Picture literals escape separately from arguments. Adjustments,
alternate calendars, elapsed or fractional seconds, automatic ordering,
conditional styles and apostrophes use caches.

Hidden setters and case-safe aliases bind. Updates in omitted structures or
outside the body invalidate definitions. Missing or duplicate declarations and
type conflicts fail. Computed, numeric or temporal variables, chapter sequences,
caption or chapter projections, interactive inputs and simple getters before
assignment or outside the body use caches.

### Tables of contents

- **Selection.** Document-wide TOCs select headings, named paragraph styles or
  both. Heading fields keep outline bounds and links. Style fields include
  automatic and contextual variants. Mixed selection needs matching native
  levels within depth. A heading selected twice uses its outline level.
  Disabled selectors are inactive. Word's 255-character argument uses its list separator.
- **Templates.** Links, dotted right-edge page numbers and one contiguous
  number-free range survive. Matching outlined styles allow decimal chapter
  numbers followed by a space. Generated styles inherit compatible formatting
  and tabs. Word supplies the right-edge tab. With custom stops, regenerating
  numbers needs one dotted right tab in the first saved entry. Unsaved
  `Contents` styles inherit Writer's `Index` with 5 mm indent steps. Unsaved
  `Index Link` is a plain link. Declared styles retain formatting.
- **Saved content.** Titles sit outside clean, unlocked fields, which keep text,
  tabs, formatting, links, nested fields and stale entries. Nested live fields
  start clean. Empty caches use one-twip carriers. Indexes follow section protection.
- **Loss policy.** Style classes, ambiguous names, `Normal`, unstyled paragraphs,
  secondary-story styles and levels beyond the requested depth or nine require
  loss permission, as do marks, chapter scope, margin-relative tabs, conflicting
  styles, unsupported templates or index types, nested, secondary-story or
  cell indexes, non-paragraph caches and nonempty creation titles.
  Unsupported generators can keep supported caches as ordinary content.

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
