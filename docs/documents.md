# Text-document conversion: ODT → DOCX

`TextDocumentConverter.ConvertAsync` reads ODF 1.2–1.4 ZIP32 with matching mimetype and manifest
identities and valid XML, paths and CRCs. Encryption and ZIP64 fail. Nonempty script and event
registries need loss permission.
[Usage](../README.md#use-the-library) · [Loss handling](../README.md#loss-handling) · [Streams and memory](memory.md)

[Settings](#document-settings) · [Text and styles](#text-styles-and-navigation) ·
[Tables](#tables) · [Pages and stories](#pages-and-sections) · [Comments](#comments) ·
[Tracked changes](#tracked-changes) · [Fields and indexes](#fields-properties-and-indexes)

## Document settings

`settings.xml` rejects malformed or duplicate values. Flags are Booleans.
`PrinterIndependentLayout` is a string and `CharacterCompressionType` is a short. Signed
32-bit revision IDs sort as unsigned.

### Editing, view and saved state

| Setting | Mapping and limits |
| --- | --- |
| `InBrowseMode`, `ShowRedlineChanges`, `LoadReadonly` | Select web/print view, revision visibility independent of recording and comments, and read-only recommendation. |
| `ProtectForm`, `ProtectBookmarks`, `ProtectFields` | Enforce form and section protection while other sections remain editable. Disabling protected sections or enabling separate bookmark or field protection needs loss permission. |
| `EmbedFonts`, `EmbedSystemFonts` | Independent preferences. `EmbedOnlyUsedFonts` and the `EmbedLatinScriptFonts`, `EmbedAsianScriptFonts` and `EmbedComplexScriptFonts` accept unrestricted embedding (false, true, true, true). Other values need loss permission. See the [font profile](#text-styles-and-navigation). |
| `RsidRoot`, `Rsid`, view area | Keep root/session IDs and accept four signed 64-bit zero coordinates. Zero IDs, sessions before the root, Writer-specific run/paragraph markers and nonzero or incomplete rectangles need loss permission. |
| Labels, master documents, database | `IsLabelDocument=false` and inactive `SaveGlobalDocumentLinks` use ordinary editing. Synchronized labels and enabled `text:global` need loss permission. Master packages are unsupported. Database names and commands must be empty and command type zero. `EmptyDbFieldHidesPara` is inactive without display fields. Lossy output keeps caches and paragraphs. |

### Typography, paragraphs and tables

| Setting | Mapping and limits |
| --- | --- |
| `AddExternalLeading`, `UnxForceZeroExtLeading` | `noLeading` is the inverse of the first. The second needs permission when true with active external leading. |
| `MsWordUlTrailSpace`, `MsWordCompTrailingBlanks` | Native trailing-space underlining and alignment. The second needs permission when false. |
| `DoNotJustifyLinesWithManualBreak`, `JustifyLinesWithShrinking` | Suppress justification at manual breaks. Shrinking switches from legacy to mode 15. Conflicting modes need permission and keep alignment. |
| `UseVariableWidthNBSP`, `IsKernAsianPunctuation`, `CharacterCompressionType`, `BalanceSpacesAndIdeographicSpaces` | Variable NBSP needs permission. Punctuation kerning requires run kerning. Compression 0–2 is none, punctuation, or punctuation and kana. Half/full-width balancing is native. Writer ignores the punctuation-kerning and compression controls. |
| `AddParaTableSpacing`, `HeaderSpacingBelowLastPara` | Add adjacent margins or take the larger. Final non-table header/footer after-spacing clears unless the second flag is true, which adds leading above 100% to the margin. Direct spacing preserves named margins. Unresolved leading needs permission. |
| `AddParaTableSpacingAtStart`, `AddParaSpacingToTableCells`, `AddParaLineSpacingToTableCells` | True uses native spacing at supported page, column and story starts, or cell bottoms for the latter two. False needs permission. |
| `UseFormerLineSpacing`, `PropLineSpacingShrinksFirstLine` | False/true use native proportions. Other values need permission. |
| `IgnoreTabsAndBlanksForLineCalculation` | Inactive with uniform Latin text or no affected whitespace. Breaks separate checks. Objects/opaque content need permission. Whitespace/formatting survive. |
| `IgnoreHiddenCharsForLineCalculation` | True uses native hidden text on ordinary mixed lines. Either value works when hidden metrics fit visible or blank lines. Other metrics/fully hidden paragraphs need permission. |
| `TabsRelativeToIndent`, `AlignTabStopPosition` | Legacy origin without an ODF default. True on the second flag uses native centered/right tabs. False needs permission. |
| `IgnoreFirstLineIndentInNumbering` | True ignores numbered first-line offsets. Writer defaults to true when it and `ConsiderTextWrapOnObjPos` are absent. |
| `ApplyParagraphMarkFormatToNumbering`, `DoNotResetParaAttrsForNumFont` | True/false let marks format native labels. Mark conflicts with the first off, or inherited decorations, need permission. |
| `ListLabelAlignmentIgnoresDirection` | False mirrors alignment. True or recognized older inputs without the flag keep physical alignment. Mixed directions use relative alignment with permission. |
| `MinRowHeightInclBorder`, `AdjustTableLineHeightsToGridHeight` | The first is inactive on automatic rows. True uses native fixed/minimum sizing with supported borders. Affected false rows/incompatible edges need permission. The second snaps heights to grid. |
| `CollapseEmptyCellPara`, `TableRowKeep` | True collapses trailing empties after nested content and uses native row keeps in ordinary body tables, respectively. False collapse, first-cell keep with row keeps off, nested tables, cell sections and secondary stories need permission. Paragraph keeps survive. |
| `InvertBorderSpacing`, `DropCapPunctuation` | False/absent adds side borders, padding and shadows to paragraph indents. True keeps authored indents. Cell borders are independent. Drop-cap punctuation needs permission when active. |
| `UseOldPrinterMetrics`, `OutlineLevelYieldsNumbering` | Either Boolean. Writer ignores both in DOCX. |

### Printing and refresh

| Setting | Mapping and limits |
| --- | --- |
| `PrinterIndependentLayout` | `disabled` uses printer metrics. `high-resolution` uses device independence, as does `low-resolution` with a warning. |
| Printer defaults | Empty `PrinterName`, `PrinterSetup`, `PrintFaxName`. Enable `AllowPrintJobCancel`, `PrintTables`, `PrintLeftPages` and `PrintRightPages`. Disable `PrinterPaperFromSetup`, `PrintPaperFromSetup`, `PrintReversed`, `PrintProspect` and `PrintProspectRTL`. Other values need loss permission. |
| `PrintDrawings`, `PrintGraphics`, `PrintAnnotationMode` | Later drawing alias wins. False needs loss permission and keeps objects editable. Annotation modes 0–3 are inactive without comments. Other values or comments need permission and use Word markup preferences. |
| `PrintHiddenText`, `PrintEmptyPages` | False hidden printing and true blank-page printing use native defaults. Hidden printing with relevant styles/fields or suppressing parity/restart blanks needs loss permission. |
| `PrintBlackFonts`, `PrintControls`, `PrintTextPlaceholder` | Native defaults are false, true, false. Forced black, form controls and placeholders need loss permission. Opposite control or placeholder flags need permission when that content occurs. |
| `ContinuousEndnotes` | See [endnote flow](#footnotes-and-endnotes). |
| `FieldAutoUpdate` | See [field refresh](#fields). |
| `ChartAutoUpdate`, `LinkUpdateMode` | Chart refresh applies to charts. Link modes 0–3 are accepted. Writer uses its profile link policy. Charts or linked sections need loss permission and keep supported previews or caches. |

### Drawing layout

| Setting | Mapping and limits |
| --- | --- |
| Floating frames, `UseFormerObjectPositioning` | Legacy modes shift the origin and mode 15 keeps it. False uses modern spacing. Offset mismatches, negative paragraph offsets under mode 15 wrapping, conflicts beside wrapped frames/tables and legacy positioning from paragraph tops/middles need loss permission. |
| `ConsiderTextWrapOnObjPos`, `ForceTopAlignmentInCellWithFloatingAnchor` | Wrap influence is inactive inline or with unbounded wrap-through. With influence, mode 14 keeps confined paragraph-relative alignment in aligned body cells with square wrap, or wrap-through with the force flag on. With influence off or wrap-through, top-level tables use native flow-constrained placement. Outside overlaps, incompatible modes and mode 15 conflicts need loss permission. Cell alignment survives. |
| `UseFormerTextWrapping` | Legacy floating wraps use native wrapping with loss permission. See [dynamic picture wrapping](#pictures). |
| `MsWordCompMinLineHeightByFly`, `ClipAsCharacterAnchoredWriterFlyFrames`, `ClippedPictures` | Inline drawings use native line height with permission. Element anchors win. Still images and inline pictures preserve native dimensions. Inline frames with clipping preserve widths with permission. Possible floating animations or placeholders need permission. |
| `DoNotCaptureDrawObjsOnPage`, `DisableOffPagePositioning` | Capture is inactive inline and for page anchors. Omission enables capture with declared wrap influence or in LibreOffice files without configuration. Other Writer configurations default to unbounded placement. The second flag keeps free wrap-through body offsets. Capture after edits, constrained page positions, unconstrained character origins, unqualified stories and unbounded mode 15 cell anchors need loss permission. |
| `BackgroundParaOverDrawings`, `SubtractFlysAnchoredAtFlys`, `PaintHellOverHeaderFooter` | True background shading uses Word paint order. False or absent over behind-text drawings needs permission. Cells receive table/row fills. Floating clipping or frames outside ordinary inline body content need permission, as do behind-text drawings with populated active header/footer stories. |
| `MathBaselineAlignment` | Inactive without formulas. With permission, linked and inline [equations](#equations) use Word alignment. |

See [editor save settings](properties.md#editor-save-settings) for format attribution.

## Text, styles and navigation

### Inline text and annotations

Paragraph order, empty paragraphs, Unicode and nested spans survive. XML whitespace collapses.
Explicit spaces, tabs and breaks stay significant. `loext:marker-style-name` formats the mark
independently. Explicit list-level formatting wins. Numbered mark positions, unmatched bullet
weight/posture and strikethrough on automatic list tabs need loss permission.

| Feature | Mapping and limits |
| --- | --- |
| Ruby | Formatted, aligned guide above the base. With loss permission, below-base moves above, one Han character may keep right-side Bopomofo with different spacing, and tabs alongside characters keep the guide with changed position. Characterless tabbed bases and unsupported links, fields, breaks or nested ruby lose the guide. |
| Two-line text | Word mode 14+ groups adjacent runs with no brackets or matching `()`, `[]`, `<>` or `{}`. Unbound East Asian face uses Latin. Other brackets are omitted with loss permission. Word displays unbroken Latin words and digits on one reduced line. |
| Kumimoji | Up to five leading Han, kana, Bopomofo or fullwidth Latin letters/digits at one size. Unmapped glyphs, markup or incompatible tracking/placement need permission and keep ordinary text. |
| Visibility | `text:display` keeps editable hidden, visible, `condition` with `text:condition="none"`, and resets. Fields and sections have separate controls. |
| Case | `fo:font-variant` keeps normal/small caps. `fo:text-transform` keeps uppercase/reset for ordinary Latin, Greek, Cyrillic, Armenian and fullwidth letters, including Turkish dotted I. Sharp S, Georgian, ligatures and accented Greek in Greek runs fall outside the profile. Lowercase, capitalization, active transforms with small caps and the 66% small-caps policy need permission. `SmallCapsPercentage66=false` uses Word’s 80%. |
| Emphasis | `style:text-emphasize` keeps Asian-only filled circles above/below, hollow circles and accents above, and resets. Other marks and mixed-script label emphasis need permission. Writer can drop added filled circles on save. |
| Background | Text/paragraph RGB and transparent resets inherit separately from cell shading in body, headers, notes and labels. Images and `draw:fill` need permission and keep solid paint. Writer can ignore a transparent automatic child reset over a colored parent. |
| Opacity | `loext:opacity` and `draw:opacity` use Word 2010 text fill, mode 14, 0–100% in 0.001% steps. At 0%, explicit RGB remains invisible and automatic color stays opaque. Opacity-only styles bind at use. Labels need a bound foreground. Opaque automatic text adapts without outlines. Editors can ignore partial opacity, freeze automatic paint or reset opacity after color edits. |
| Relief, outline and shadow | Editable emboss, engraving, outline/reset and one `fo:text-shadow` with sRGB/resolved foreground, signed offsets and optional blur. Opacity overrides relief but keeps an outline. Otherwise relief overrides outline/shadow. Conflicts need permission. The first stacked shadow and supplied sRGB are retained, and unresolved automatic foreground uses black. Relative/device offsets and system colors are omitted. Writer uses a preset shadow. |

### Styles and fonts

Named parents resolve by family. Automatic styles and aliases resolve within their part. Font
aliases can also resolve from `content.xml` in `styles.xml`. Missing references, duplicates and
inheritance cycles fail. Named paragraph next links allow forward references, cycles and self-links.
Omission continues the style. Automatic paragraphs use the common parent's next link. Explicit
automatic or nonparagraph links need permission. Named paragraphs keep parent links and vertical
margins subject to resets and automatic overrides. Other properties generally resolve at conversion.

Word style names allow 1–253 UTF-16 units, excluding surrounding whitespace, tabs, carriage
returns and ASCII commas. With permission, invalid and duplicate names use generated labels that
preserve bindings. A matching key or first declaration reserves the original label. Captions keep
authored names.

Canonical Writer Heading, List, Caption and Index use native identities. Qualified Text body based
on Standard maps to Body Text in paragraphs, next links and TOCs. Conflicting names, contextual
spacing, automatic children and ambiguous order need permission. Empty Standard uses Normal with
qualified default geometry and no competing name or TOC. Zero default margins can carry 100% line
height. With permission, ordinary Writer 26.8 defaults, matching Heading and Body Text parents and
an unused unnumbered outline expose more native styles. Competing names keep their roles.

| Writer style | Qualified editable behavior |
| --- | --- |
| Heading 1–9, Title, Subtitle | Inherit Heading face and keep local level, size and spacing. Applied unnumbered headings and centered titles/subtitles inherit Western face in unstyled text. |
| Quotations | Native Normal parent with equal side insets and local spacing. Unstyled text without local run formatting inherits Western face and absolute size. |
| First Line Indent, Text Body Indent | Body Text First Indent and Body Text Indent keep native parents and indents and inherit typography and spacing. Unstyled Text body indent inherits Western face. Writer can keep initial vertical margins after editing Body Text and reopening. |
| Hanging Indent, Preformatted Text | Existing Hanging Indent follows one unled absolute left stop beyond the leading indent. Preformatted Text follows Western face after reopening. |
| Standard and immediate bold-only automatic child | Inherit Western face, absolute complex size and Standard's pair kerning through Normal. Ordinary Standard also inherits East Asian face. Writer can retain the original East Asian face and Latin size for Han typed within a Latin run. |
| Caption, List, Numbering 123 | Caption follows parent face on existing and new paragraphs and keeps margins and line-number suppression. List follows Body Text face at first use and in unnumbered text. Numbering 123 does likewise for first-level decimal paragraphs whose automatic style adds only numbering. |

Explicit faces, scripts and overrides stay independent. Named roman, swiss, modern, script,
decorative and fixed or variable pitch hints stay native. Equal names merge hints. Conflicts keep
the first with permission. System-family selection needs permission. Exact unbound Writer duplicates
and matching Asian or complex hints can share warnings. Embedded fonts can supply missing families.
Other missing families need permission.

Static TrueType and CFF OpenType keep bytes, subset and embedding permissions, aliases and four
regular, bold or italic variants. Valid fonts can supply missing families, linking flags and maps.
Descriptors must agree. The converter checks bounds and checksums without decoding glyphs. Unused
fonts stay unbound. Equal files share bindings and competing files warn. Variable and CFF2 fonts,
collections, web fonts, unsupported descriptors and invalid families or maps are omitted. Editors
can rewrite fonts on save.

### Character and paragraph formatting

| Formatting | Supported subset |
| --- | --- |
| Runs | Latin, East Asian and complex faces/aliases, 1–1638 pt sizes, bold/italic and resets, RGB or automatic color. Effective fonts, including in equations, max out at 31 UTF-16 units. |
| Placement | Superscript/subscript, percentage offsets, relative heights and baseline resets. |
| Paragraphs | LTR/RTL, alignment, spacing, indents, mixed-script autospace, keeps, paired widow/orphan counts and native tabs. |
| Lengths | pt, in, cm, mm and pc, rounded to half-points or twips. |

Underlines use RGB or font color. Automatic or bold single lines support solid, dot, dash, long
dash, dot-dash, dot-dot-dash and wave. Double lines support solid and wave. Single solid can skip
spaces. Other widths fall back to automatic. Fixed colors bind at use. Named pattern and weight
survive font-color resets. Other combinations need permission.

Single and double solid strikethrough use automatic weight, continuous spacing and font color.
Inherited effects bind to runs and labels. Other patterns, colors, widths, word-only lining and
replacement glyphs need permission. Text and line count survive.

Editable RGB paragraph borders support solid, dotted, dashed and double strokes and resets. Word
rounds strokes to eighth-points and offsets to points. Insets over 31 pt, independent adjacent
edges, differing partial boxes and unbound vertical padding need permission. Paragraph, cell and
page double borders use explicit inner, gap and outer widths. Equal, thin and thick presets remain
editable. Other components use similar equal widths, or generic width for pixels, with permission.
Other strokes ignore components. Physical components also set paragraph insets.

Black unblurred lower-right shadows stay editable if both offsets match all four single strokes.
Other shadows are omitted with permission. Unsupported Word editor widths keep their stored size
with permission.

### Text flow

#### Indents and numbering

`style:auto-text-indent` uses one character for Japanese/Korean and two for other
supported languages. Resets restore inherited or explicit lengths. The font-relative mode
requires absent Writer configuration or `AutoFirstLineIndentDisregardLineSpace=true`.
Line-spacing-based mode, independent run formatting, opaque starts, numbered starts and drawing
labels need loss permission.

Left decimal line numbers keep intervals 1–100 (default 5), positive offsets to 22 inches,
continuous/per-page counts and a named character style. `text:number-lines` inherits and resets
inclusion. Word treats zero offset as automatic. Lossy output uses one twip for offsets rounding
to zero and disables numbering when missing. Local `text:line-number` restarts in explicitly enabled groups, disabled configurations, other
formats/margins, omitted empties, counted text boxes, separators and role collisions need permission.

Qualified single sections keep dormant intervals and offsets. Clear Normal's suppression to
resume. Caption and Index remain excluded. Writer uses the default Western face, absolute size
and color with a positive offset and empty named Line style, or when resuming an implicit dormant
style. Other disabled cases resume with native defaults. Pagination and empty-paragraph counts can vary.

#### Hyphenation

Automatic hyphenation inherits by paragraph and story. Resets and unused or generated paragraphs
are inactive, although Writer defaults can affect inactive paragraphs and labels. Dictionaries
determine breaks.

| Property | Supported values |
| --- | --- |
| `fo:hyphenation-ladder-count` | `no-limit` (default) or 1–65,535 consecutive lines. |
| `loext:hyphenation-no-caps` | Allow (default) or skip all-capital words. |
| `loext:hyphenation-zone` | `no-limit` or omission maps to native zero (Word uses 360 twips and omits it on save). Positive zones of 1–31,680 twips need mode 12 or 14. |
| Word mode 15 keeping | `fo:hyphenation-keep="auto"`, single-column `page`, and `loext:hyphenation-keep-type="column"` move the word. `loext:hyphenation-keep-line="false"` moves the line. Writer defaults to column keeping and moving the line. |

Character, table and label policies, unmapped limits, `HyphenateURLs` with active hyphenation,
and multicolumn page keeping need loss permission. Keeping then overrides positive zones, disabled
external leading and enabled page-start spacing. Text, links and native hyphenation survive.

#### Tabs

Custom sets replace inherited stops, including empty resets. Up to 64 records including clears
fit within ±22 inches after resolution. Stops default to the leading indent. Only paragraph
defaults set outer-margin origin (`text:relative-tab-stop-position`) and global interval
(`style:tab-stop-distance`). ODF 1.4 position wins over the legacy flag with a warning. A default
graphic `loext:tab-stop-distance="0"` uses the global interval.

| Editable stops | Requirements |
| --- | --- |
| Unindented LTR body | Unled or dot-led left, center and right through the owner, immediate named child or plain named chain. Explicit outer-margin origin adds hyphen, underscore and middle-dot leaders. |
| Indented body, outer-margin origin | Positive leading indent on the non-root owner or immediate non-root named parent. Bold, italic or opaque color can be local. Right and first-line indents remain live in complete groups. Nonnegative overrides need three positive inherited indents. Hanging, incomplete overrides and replacements stay direct. |
| Note continuations | Three positive indents, unled outer-margin left stop and optional centered dot-led stop. Up to two plain named styles connect owners, or three in existing notes with pairs. When both fit, separate owners can supply trailing and leading/first-line indents. Return inherits stops and indents into ordinary repeating successors, including local properties. |

Immediate note children can own bold, italic or opaque color, and all three in plain Latin text
without ancestor emphasis. Paired stops allow zero/positive first-line and trailing overrides,
alone or together. The first stop must follow the line start. Trailing overrides need both stops
inside one column. Centered text near the edge can shift.

Without a grid, paired stops that fit allow exact or minimum height on the immediate child
alongside positive first-line or trailing indents. Both positive indents stay editable in Writer.
Inline formatting and local height with zero indents stay direct. Ordinary repeating successors
in new notes can inherit minimum height and keep local margins with one unled inherited left tab
and three positive indents.

Decimal tabs need authored `.` and explicit `en-US`. Word uses the host separator for tabs and
`decimalSymbol` for fields. Explicit dot, hyphen, underscore or middle-dot overrides line style.
Single solid, dotted and dashed lines use native leaders.
[Host separator](https://support.microsoft.com/en-gb/word/use-decimal-tabs-to-line-up-numbers-with-decimal-points) ·
[DOCX `decimalSymbol`](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.decimalsymbol)

Other delimiters and leader patterns, double lines, colors, widths or placements, cell-default
intervals, positive extensions, active zero intervals and shifted indent-relative grids need loss
permission. So do `TabOverflow` on custom stops and `TabOverMargin` or `TabOverSpacing` on all
stops, including after edits. Tabs, stops and interval survive.

#### Language and text metrics

| Property | Mapping and limits |
| --- | --- |
| East Asian punctuation | `text-autospace` (none/ideograph-alpha), `style:line-break` (normal/strict) and `style:punctuation-wrap` (simple/hanging) inherit/reset independently. Punctuation depends on language. Writer ignores the DOCX autospace and strict-break off flags and reverses the hanging flag. |
| Languages and scripts | Latin, East Asian and complex fonts and languages inherit separately. Full RFC tags win. Numbering needs complete locales. Script or country alone needs permission. Default graphic styles with language/country none and no script/tag inherit containing language. |
| Size and weight | Named paragraph, character and cell styles resolve relative size/offset against the script parent or default (12 pt fallback). Half-point sizes, normal/bold at 400/700. Invalid weight fails. Word keeps separate complex size, weight and slant, plus East Asian styles/runs. Unmapped scalars follow preceding script, initially Latin. |
| Kerning and tracking | Inherit independently, with normal spacing resetting to zero. Twip rounding within ±22 inches. Pixels need permission. Writer kerns at any nonzero native threshold. |
| `style:text-position` | Offset and height inherit together. Bare `super`/`sub` chooses auto alignment and size. Numeric offsets use unscaled script height. Default height is 58% off baseline and 100% on it. Explicit height with auto alignment rises 33% or drops 8%. Round once to half-points. Outside ±22 inches or 1–1638 pt fails. Relative placement needs bound definitions and compatible numbering labels. |
| `style:use-window-font-color` | A local selector outranks local RGB, which outranks inherited automatic color. False restores bound RGB or default black. |

Disabling one-word expansion needs a centered named paragraph without local final-line alignment.
Incompatible script metrics in labels/note marks, other weights, oblique, font lists, relative
automatic/default values, list-level relative sizes and relative sizing with nonzero offsets need
loss permission. The first listed face or supported size survives. Defaults are Liberation Serif
12 pt, black, ordinary text and zero paragraph spacing.
[ODF script classification](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-style_script-type)

#### Direction and paragraph spacing

LTR/RTL inherit and reset (`page` selects LTR). Logical alignment follows direction. Physical
edges stay fixed. Vertical/sideways and automatic direction or RTL objects need permission.
Body inheritance generally needs a master-style group, named owner/child and no competing default.

| Property | Editable inheritance |
| --- | --- |
| Center or physical right | Unindented LTR chains. Explicit LTR allows positive side margins when the first line starts at/after the body left edge. Center inherits direction. Right keeps it explicit. |
| Center/right with spacing | Unindented explicit LTR owner. Plain child or positive vertical margins with contextual spacing off. Right needs a separate named left reset. Center needs unoverridden alignment. |
| Justify or physical left reset | Unindented LTR, plain children. Resets require a qualified right ancestor. |
| Logical start/end | Unindented LTR/RTL named chains. A terminal automatic style keeps explicit direction with paired margins and contextual spacing off. |
| Pagination flags | One plain intermediate can connect a child to `fo:keep-with-next` or `fo:keep-together`. The latter needs fixed line height and widow control off. Descendant overrides block inheritance. Both flags can follow plain chains from one or two adjacent owners, including a positive-left-only intermediate and later plain child application. |
| Indents | Named body/cell styles, top-margin-only automatic children and plain descendants. Automatic paired margins can follow indirect chains. Explicit zero and parent-equal remain local. |

In plain Writer body flow, a directly applied immediate child with its own keep-lines can keep
Western size and widow control editable on a named parent with matching widow and orphan counts of
zero or two. The parent can keep exact line spacing, or a minimum height or ratio above 100% when
the child owns a nonzero signed trailing indent. The child can keep a fixed hanging offset
inside a positive leading indent supplied by either style. When the parent owns the leading
indent, the child can also own just the trailing indent or add a fixed first-line offset or
a zero reset. With a positive parent indent and nonzero trailing indent, the same geometry can pass
through plain named intermediate styles. A separate intermediate can own the trailing indent
while the used child owns a fixed first-line offset. Qualified descendants retain local
geometry, ratios, size and widow overrides. Contextual paragraphs in the hanging, minimum and
proportional paths use their authored styles directly.

With both pagination flags and a positive ancestor left indent, a named child can own signed
side or fixed first-line/hanging indents, nonnegative paired margins, and contextual spacing.
Local 50–100%, above-single, exact and minimum heights remain editable without competing leading.

Plain body text and face-only spans inherit Western size from an explicit owner or default bound
to Normal. Contextual siblings and paragraphs can use that default when no authored style claims
Normal. Font-relative Latin indents follow a size-owning root through up to two named descendants.
A root can also own a positive leading indent while one named child owns a signed trailing
indent. The same side indents remain editable in a plain grandchild or one with a fixed first-line reset.
DOCX stores character units. A named descendant that explicitly turns off automatic indentation
can keep a fixed first-line offset or hanging indent while inheriting Western size from the same
owner. A later-applied style leaves direct run sizes in place. Editors can compute different
positions with local run sizes. Writer reopens with its automatic switch off.

Cell indents need a top-level fixed-width body table, nonnegative left and zero right insets.
Single columns allow left/center alignment. Multiple positive absolute columns allow center or,
in single-column flow, left/right. Fallback, repeats, headers, merges, explicit row heights and
vertical center/bottom alignment keep direct formatting.

Top, middle and baseline character alignment inherit through named styles with automatic child
overrides. Bottom and explicit automatic keep inherited alignment with permission. Widow and orphan counts inherit separately. Pairs of two enable control and pairs drawn from zero and one disable it. Other pairs keep inherited control with
permission. Contextual spacing suppresses adjoining margins when both paragraphs enable it with
the same style or named parent. Local margins, resets and run/mark formats win. Conditional styles
are unsupported.

| Height | Editable inheritance |
| --- | --- |
| Fixed and proportional body | Named styles and top-margin-only automatic children keep fixed, 50–100% and above-single heights. Automatic paired margins keep fixed height, plus above-single height with contextual spacing off. |
| Fixed named descendants | Plain master-group body descendants, including later application and paired margins with contextual spacing off. |
| Fixed cells | Fixed width, one section, no grid. Named owners, plain children and immediate children with positive top margin, zero bottom and contextual spacing off. One intermediate may own an override/reset. Other local overrides stay direct. Automatic-width cells mask edits through direct height/contextual spacing. |
| Minimum | Named styles in single-section grid-free body, including one or two links with editable intermediate in master-style groups. Named children qualify in active auto-height default headers/footers without a separate gap. |
| Fixed drawings | Fixed run-through frames need explicit paragraph offsets. Automatic paired margins with contextual spacing off also qualify for fixed bottom-to-baseline inline frames with normal spacing and zero margins/offsets. Top-to-baseline uses an unraised Word run with four explicitly zero margins. |

Explicit `fo:line-height` overrides inherited minima and extra leading. Word can drop
parent-equal alignment, Keep With Next or heights on save. Proportions round to 1/240 line,
lengths to twips. Heights outside positive native units fail with `UnsupportedInput` and
diagnostic `FormatLimit`. Standalone zero `style:line-spacing` resets to normal. Other extra
leading, pixels, font-independent spacing, and minimum plus leading need permission. Writer can
clamp below 50%.

Word measures blank paragraphs and final empty lines by the mark. Different default fonts or
break/whitespace formats and joins across incompatible properties/sections need permission.
Breaks, whitespace, formatting and hidden marks stay editable.

### Links and bookmarks

Links keep labels, formatting, whitespace, tooltips, frames and supported on-request, new and
replace behavior. Relative links leaving the package rebase to the target location. Targets
stay unopened. Word's Hyperlink style takes opaque color and single underline on ordinary
Writer Internet Link body links. Explicit paint stays local.

Point/range bookmarks allow forward links and overlapping or cross-paragraph ranges in one
story. Safe ASCII names up to 40 characters survive. Other names and collisions are renamed,
with internal links updated. External deep links need the converted name. Self-links target
the document start. Duplicate or unbalanced IDs fail.

Unmapped package/object/heading fragments, XML-ID/RDF semantics, named anchors, automatic
activation and visited styles need loss permission and keep labels. Tooltips over 260 characters
and frame names over 255 warn and are omitted.

## Lists, headings and tables

### Lists

Nine levels retain starts, restarts, headers, continuations and multi-paragraph items. The
first direct paragraph advances numbering. Sublists keep implicit ancestors, and explicit
continuations cross gaps. Named and automatic scopes, inheritance and local font aliases survive.
Active levels above nine and counter overflow fail. Extra definitions and names over 253 UTF-16
units need permission. Shortening preserves bindings, counters, commas and character boundaries.

Decimals, repeated Latin letters (a…z, aa, bb…), Roman numerals, suppression and Unicode bullets
keep modern alignment, indents, margins, tabs, separators and fonts, or legacy minimum distance. Mixed-direction physical alignment and first-line
offsets with reserved label space need permission. `NoNumberingShowFollowBy` keeps separators even
for empty labels. `TabAtLeftIndentForParagraphsInList=true` enables the hanging indent and list
stop. Later stops skipped by Writer but used in Word mode 15, or tabs between the inner and list
stops when the indent stop is off, need permission. Authored tabs survive.

| Format | Mapping and limits |
| --- | --- |
| `number:num-list-format` | Literals and reordered/repeated placeholders. `style:num-list-format-name` overrides legacy affixes and display level, and the declaring part wins. Suppressed counters and references above the current level contribute no number. Numeric bullet placeholders and literal percent-digit sequences need permission. |
| `loext:num-list-format` | `%1%`–`%9%` replaces affixes. Suppression keeps inferred outer affixes and drops ancestor literals through the next percent sign. Missing levels warn and stay literal. Trailing suppressed references, conflicting names and inline bullet formats need permission. Named format or bullet wins. Word can drop repeated current-level placeholders on save. |

Literal text can replace missing ancestors while the current counter stays live. Word can
truncate patterns after 31 UTF-16 positions, treat references beyond level nine literally or drop
line feeds. Placeholders count as one position. Such patterns and `UnbreakableNumberings=false`
for breakable bound labels need permission. Writer can wrap labels without the flag.

Affixed and supplementary-plane bullets use constant templates. Sized embedded PNG/JPEG bullets
stay editable with permission. Other images, synchronized letters (aa, ab, …), cross-level
consecutive counters, item overrides, numbered paragraphs, bullets sized other than 100% and
percent affixes need permission. Item text survives.

### Headings

Levels 1–9 share outline and heading-style counters. With `UseOldNumbering=true` or omission in
Writer, missing ancestors display start minus one and first headings use start. Otherwise missing
ancestors consume initial values. Higher headings reset lower levels. Suppression preserves
the count. Enabled restarts use the specified value or zero. Nested headings leave list counts intact.

Defaults keep outline metadata while existing body paragraphs suppress inherited levels. Unused
canonical Writer 26.8 Heading 10 may retain its named formatting at body-text level with permission.
Active or inherited use fails, as do headings above nine. Extra definitions need permission.
Heading IDs, conditional styles and broader heading references are outside the profile.

### Tables

- **Structure and styles.** Up to 63 columns, rectangular merges, unmerged repeats, nesting,
  paragraphs and lists. Overlaps, out-of-grid merges, missing covered cells and vertical merges
  in repeats fail. Missing trailing cells become empty. Duplicate XML IDs warn and use the first.
  Resolve parent, row, column and family styles. Local text wins. Names become captions and resolved
  row, column and cell formatting stays editable.
- **Layout.** Keep widths, weighted fixed columns, both alignment axes, indents, heights, splits,
  contiguous leading headers, fills, padding and borders. Fixed/minimum heights inherit separately.
  Optimal rows grow from minima. Heights max out at 31,680 twips and fixed heights round to at
  least one. Named tabs and inherited indents remain editable in left-aligned fixed-width body
  cells with fitting stops, or centered tables with multiple absolute columns fitting the body.
  Immediate children can keep bold, italic or opaque color.
- **Vertical text.** Direct `tb-rl` maps to editable `tbRlV` with permission in unmerged,
  unrepeated top-aligned cells of fixed-height rows in left-aligned fixed-width body tables
  with multiple absolute columns and collapsed borders. Geometry can differ. Other cases
  lose vertical text direction. Writer can save `tbRl` instead, changing glyph orientation in Word.
- **Borders.** The wider exact-decimal edge owns a collapsed pair before rounding. Excess
  precision fails. Explicit sides override shorthand. Generic [double borders](#character-and-paragraph-formatting)
  split into strokes/gap of 0.25–12 pt unless components are set. Word can draw competing partial
  borders separately. Merge segments without an owner keep source borders with permission.

Separate borders, formulas and types, covered-cell content/styles, noncontiguous headers and
weights without total width need loss permission.

## Pictures, pages and stories

### Pictures

Manifest PNG, JPEG and SVG bytes survive, including unused images. Package IRIs allow escapes
and dot segments. Missing or malformed members fail. SVG validation resolves no external
resources. The first supported variant wins. Office 2019+ SVG binding keeps a following PNG/JPEG fallback.

Inline, paragraph, character and page anchors keep fixed sizes, supported reference areas,
alignment, offsets, stacking, mirrors, metadata and whole-image links. Square, top-bottom and
run-through wrap keep unlimited counts. Finite counts need permission. Repeats receive unique IDs.
First-page standalone frames use the first paragraph or a one-twip carrier. Later frames need
explicit page sequences. Nonpositive `ImagePreferredDPI` uses Word's insertion size. Positive
values need permission and leave existing sizes intact.

| Effect | Mapping and limits |
| --- | --- |
| Shift and opacity | Baseline shift combines with text shift within ±22 inches. Opacity inherits and multiplies pixel alpha at 0–100% in 0.001% steps. |
| Raster color | Standard mode, 100% gamma, zero brightness, contrast and channel adjustments, inversion off. Active adjustments need permission. |
| Crop | Signed physical insets to 0.001% and `auto` reset for density-tagged PNG/JPEG without EXIF. Empty crops fail. SVG, missing density or EXIF lose cropping with permission. |
| Transform | Ordered translation/rotation for fixed run-through pictures with page-relative offsets. Other anchors, group members, scale or shear need permission. |
| Shadow | `draw:shadow` inherits visibility, RGB, opacity and signed offsets. Visible shadows need color and both offsets. Inline flow reserves extents when both opacities are nonzero. Blur and `style:shadow` need permission. |
| Wrap contour | Fixed floating raster keeps one implicitly closed polygon or straight path inside the original image, in pixels or density-based units. Outside/full wrap keeps the side. Crop, mirrors, regeneration, curves, multiple rings and unsupported anchors lose contours with permission. `NoClippingWithWrapPolygon=true` disables paint clipping. Word stores paint and wrap separately. |

Direct unparented watermark styles on fixed ungrouped paragraph-anchored body pictures can use
editable brightness/contrast with permission. They need opaque 8-bit RGB PNG without ancillary
chunks, interlace, crop, transform or conflicting effects.

Floating dynamic wrap uses two-sided square wrapping with loss permission. Only this wrap uses
`SurroundTextWrapSmall`. A nonnegative `style:wrap-dynamic-threshold` requires `style:wrap="dynamic"`.

External/base64 media, picture text, frame objects and conditional mirrors need permission.
Missing dimensions can use PNG/JFIF density or 96 dpi and intrinsic ratio. SVG-only frames
without both dimensions are omitted. EXIF orientation and color management are unsupported.

### Shapes and text frames

Word 2010+ edits square/rounded rectangles, full circles/ellipses, straight lines and enhanced
rectangles with full rectangular paths, text areas and standard connection sites. Literal Writer
view boxes and imported width/height guides qualify. [Shape anchoring and wrapping](#pictures)

Groups keep nested order, geometry, names, descriptions and pictures. Labels keep paragraphs,
styles, spans, links and whitespace. Solid fills/strokes, opacity, widths, supported shadows
and insets stay editable. Default `lr-tb` uses native orientation. Other writing modes, independent
child anchors, drawing overrides, empty/collapsed groups, group effects, transforms and unlisted
contours need permission.

Grouped connectors attach at sibling rectangle side midpoints. Routes can be straight, up to five
orthogonal segments or one to four open cubics within 0.02 mm per axis of a preset. Explicit sides
allow two twips per axis of Writer rounding. Inferred sides need a unique match within 0.01 mm.
Word reroutes on edit. Writer can lose attachments. Lossy output keeps supported saved routes
and sites. Standalone connectors become lines and single open paths, including nonpreset cubics,
become freeforms without routing/attachments. Inline starts can derive from the saved baseline
with matching end displacement. Two rectangle sites can establish translation in a paragraph with
fixed offsets. Square-wrapped paths can overhang fixed-margin single-column pages. Other routes
warn and are omitted.

Frames keep fixed width, fixed/content height, inline/floating placement, solid fill, uniform
borders and padding. Fixed frames can join groups. Stories keep supported paragraphs, lists,
tables, links and inline pictures.

| Feature | Mapping and limits |
| --- | --- |
| Direct pictures | Fixed run-through frames with known insets can keep edge, content or margin offsets with permission. Uniform borders supply width. Pictures on the frame's side share a resizable group and native stacking. Explicit paragraph offsets keep layers anchored when moved. Other floating pictures become inline, in separate paragraphs when standalone. |
| Width and bounds | Word sizes unbounded nonwrapping frames from available single-column width and fonts. Fixed width wraps. Variable bounds, tables/manual breaks in auto width and `FrameAutowidthWithMorePara` warn. The latter uses container width for multiparagraph frames. Equal positive bounds fix size. Auto height needs room for content. Lossy output drops caps and uses positive minima as initial heights. |
| Chains | Fixed named floating frames link in the body or one header/footer. Continuations may use an empty paragraph. Unmapped chains keep separate stories, repeated links use the first expanded copy, and nested boxes need permission. |

### Equations

Inline MathML and manifest-linked formula frames become editable Word math. Matched StarMath
must agree in `func` spelling, delimiter direction and operand scopes. Unsupported structures
and unverified StarMath keep supported previews with loss permission.

| Feature | Editable subset |
| --- | --- |
| Tokens and grouping | Identifiers, numbers, fixed operators, text/rows and square/indexed roots. StarMath adds escaped quotes, decimal/scientific numbers, infinity, Greek names, unary signs and Latin trig, exponential and log keywords. Juxtaposition preserves groups and differentials. |
| Fonts and size | MathML token/`mstyle` normal/italic/bold/bold italic, with native or editable sans/monospace. StarMath `bold`, `nbold`, `italic`, `nitalic` scope weight/slant and `font serif`, `font sans`, `font fixed` cover Latin names, digits and quoted text. Greek/operators retain native styling. Formula settings choose fonts. Liberation Serif/Sans/Mono map to Times New Roman/Arial/Courier New. MathML sizes and StarMath `size` use half-points, with explicit operand sizes or relative defaults. |
| Color | Token, rule, radical and delimiter paint, including StarMath RGBA. Independently colored delimiters become literal operators with permission. |
| Scripts and fences | One script pair per side, centered/mixed scripts and missing slots. `rsub`/`rsup` and `sub`/`sup` accept either order. `mfenced` and expanded rows keep paired/one-sided fences, uniform separators including `mline`, and independently sized fixed or growing nested edges. Mixed separators use diagnosed literals. |
| Fractions and hidden math | Barred, barless and bevelled fractions, `over`, `frac`, `wideslash`, `binom`, linear `slash` and fixed reverse slash. `widebslash` keeps operands with fixed slash under permission. Custom rule thickness/alignment needs permission. `mphantom`/`phantom` keep editable hidden content and space. |
| Arrays | Short rows pad with empty cells. Consistent alignment wins, conflicts warn and take table default. StarMath stacks and `newline` use arrays (one column for uniformly left/right). Blanks survive. Overrides, spans and labeled rows need permission. |
| Accents, operators and limits | Fixed hats/dots/tildes, stretched vectors, over/underlines and annotated over/underbraces. Stretched hats or fixed vectors need permission. Grouped sums, products and integrals preserve bounds. Side bounds use n-ary constructs and vertical/mixed placement stays editable. `lim`, `liminf`, `limsup`, `from`, `to` preserve grouped vertical limits. |

Fixed dimensions, custom offsets, floating placement, other stretching and unmapped formatting
need loss permission. Unmapped object/display settings are diagnosed.

### Pages and sections

#### Page starts and grids

Pages keep dimensions, margins, orientation, alignment and numbering. Explicit default layout
wins. The first-block master or Writer's last Standard supplies initial pages/stories.
`style:display-name` overrides `style:name` when nonempty. Paragraph/table masters start pages,
including repeats. Cell masters are inactive.

Numbering restarts need page starts. `auto` clears inherited breaks/restarts and permits both
`fo:break-before` and `fo:break-after`. Geometry, masters, restarts and table boundaries use
section controls. Ordinary breaks keep the section. Later master-bound restarts can use odd/even
sections with parity pages, shared stories and margins.

Named Page Before remains editable through plain children, including `auto` resets, in single-column,
grid-free body flow. Visible unprotected sections of matching geometry allow one three-level
chain or independent two-level chains. Shared owners or three or more chains each need an active
break. A later same-owner break can keep the first dormant. Incompatible descendants or stories,
tables, headings, section entry, active break-after, column breaks, masters and restarts use
direct breaks or sections.

- **Grids.** Horizontal grids need compatible metrics, explicit base height and zero ruby height.
  Snap off clears inherited/cached flags. Centering, ruby baselines, visible/printed rules and
  snapping exact, non-100% proportional or above-pitch minimum heights need permission.
  `MsWordCompGridMetrics=false` also affects non-grid CJK. Ordinary paragraphs inherit snapping
  through a child or one plain intermediate. Unindented left-aligned children can own positive
  margins with contextual spacing off. Word can drop parent-equal settings on save.
- **Column breaks.** `TreatSingleColumnBreakAsPageBreak=true` keeps qualified later paragraph breaks
  live as page breaks in one column and column breaks after widening. False/omission leaves them
  dormant. Leading breaks, body-boundary break-after and breaks before tables need permission.
- **Page sequences.** `text:page-sequence` keeps authored blanks, masters, ordered page drawings
  and frame links. Flowing body blocks are incompatible. Unsupported anchors/drawings need permission.

#### Margins, gutters and borders

Mirroring swaps margins/gutters on even pages. Mixed policies use the first, and mirrored top
gutters fold into the top margin, with warnings. Separate gutters preserve body area and columns.
`style:margin-gutter` and `loext:margin-gutter` inherit or reset at zero. `GutterAtTop` overrides
binding side. Top gutters default to zero width. Gutters must fit the binding margin and be
nonnegative. Geometry uses the 22-inch/twip limits. Negative margins reset with warnings.
Unsupported flow needs permission.

Insets include strokes and padding. Page borders use the [paragraph stroke palette](#character-and-paragraph-formatting).
Word uses one offset origin, text or page. Incompatible offsets and unequal mirrored horizontal
insets need permission, retaining exact body insets. Black lower-right shadows need equal offsets
matching strokes within half a twip.
Other shadows need permission. Inset from an omitted single unblurred shadow survives.

#### Columns, sections and protection

Sections become bookmarks with live links. Equal columns/gaps or positive weighted columns with
adjacent indents are supported. Unstyled nested sections use one column and restore enclosing
columns. Boundaries attach to paragraphs or one-twip carriers after tables. Final columns can
restore directly. OOXML allows 32,767 columns and Word 45. Unequal columns store count and
fixed widths, which can respond differently to margin/gutter edits.
[Word's explicit count requirement](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/ef7027d4-e05d-473b-8777-dcc2aee91935).

With permission, active separators become centered black rules between occupied columns.
Width, pattern, position and extent can differ in asymmetric layouts. Disabled or zero stays off.
Column breaks override separator changes.

Password-free protection keeps body defaults, nested exceptions and adjacent/terminal locks across
supported text, lists, tables and columns. Word can split nested locked ranges. Keys, empty ranges
and protection in cells, secondary stories or history need permission.

Different automatic masters, side-only pages, outer indents, unbalanced columns, conditional,
hidden or linked sections, cell page/column changes and incompatible boundaries need permission.
Cached text stays editable and links stay unopened. Invalid references and unrepresentable
geometry fail.

#### Page backgrounds

Opaque full-page fills become editable page color. Master automatic drawing-page paint overrides
local paint with a warning. Transparent, none, zero opacity or empty background images without
local fill clear the page. LibreOffice inputs or `PrintPageBackground` can use default paragraph
shading.

With permission, a sole translucent full-page solid drawing fill blends against white. Other
translucency uses solid color. Mixed colors, border-clipped fills, unqualified links and nonempty
images need permission. `PrintPageBackground` is inactive without paint and otherwise uses Word's
preference with permission.

### Headers and footers

Ordinary, left and first stories keep paragraphs, lists, tables, links, images, headings and
navigation with part-local styles and counters. Missing variants fall back to ordinary. Absent or
disabled stories clear inheritance. Disabled content stays in unused parts. Masters govern first
pages and continuous column sections inherit stories. Qualified auto-height Writer headers/footers
without a body gap let Header/Footer own center/right stops. Competing children keep direct tabs.

Margins, borderless tables and one-twip carriers retain fixed/minimum height, gaps, indents and
dynamic spacing. Heights must be positive. Nonzero outer margins, borders, background, padding,
page/column controls, notes or variable updates need permission. Next masters need matching stories.

### Footnotes and endnotes

Body notes keep live references, cross-story links, separate parts and custom marks. Decimal
footnotes start at one at the page bottom and may restart per page. Lower-Roman endnotes start
at one at the end. LibreOffice `meta:generator` uses zero-based offsets. Others declare the first number.
Repeats have distinct IDs/bodies, and custom marks leave counters unchanged. Continuous nondefault
Roman/decimal settings without active endnotes need permission. Writer can drop them on save
before first insertion.

Word uses continuous endnote flow. `ContinuousEndnotes=false` needs loss permission when
endnotes are present.

`text:citation-body-style-name` formats references and `text:citation-style-name` formats marks.
A qualified `text:default-style-name` creates paragraphs via Footnote Text or Endnote Text while
existing Writer note styles stay distinct. Name conflicts or incompatible parents use native insertion.

| Editable note style | Requirements and limits |
| --- | --- |
| Contextual successors | With permission, a noncontextual creation style can lead to positive paired margins in a repeating contextual style. An ordinary repeating terminal style can have zero top and positive bottom if the creation style has zero bottom. Word follows named edits. Writer can retain saved spacing and copy the terminal margins on Return. Citation size and pagination can differ. |
| Script formatting | Creation or ordinary repeating successors can inherit script faces, locales, sizes and color when Latin/East Asian sizes match. Local complete East Asian locale, East Asian/complex face or absolute complex size stays independent. Word can carry a typed locale into the next paragraph and use shared size for Arabic. |
| Line height | A named style adding only height owns exact or minimum height in direct continuations or through one plain named intermediate in unnumbered continuations. Positive top and zero bottom margins can be local with contextual spacing off, through one intermediate for minimum height. The first numbered paragraph stays direct. See [height with tabs](#tabs). |

- **Numbering gap and columns.** `NoGapAfterNoteNumber=true` keeps native spacing. Lossy output can
  omit an automatic gap while retaining text, indent and whitespace. `FootnoteInColumnToPageEnd`
  needs mode 15 with one note column per section on single-column pages with multicolumn sections.
  Multicolumn pages, positive hyphenation zones, disabled external leading and enabled page-start
  spacing need permission.
- **Scope and pictures.** Section/chapter options, masters, affixes, synchronized letters,
  continuation notices, nested notes and header/footer notes need permission. Inline pictures
  survive and floating pictures can become inline with permission. Fixed unlabeled opaque
  inline-baseline rectangles without stroke/shadow/transform can keep size and paint as SVG.
  Other drawings and frames keep ordinary label text with permission.
- **Separators.** Complete solid/disabled separators keep RGB, thickness, alignment, spacing and
  0–100% body-relative width in 0.1% increments. The initial layout supplies ordinary and continued
  rules, including new notes. Conflicting layouts, patterns, incomplete declarations and unsupported
  percentages need permission. Zero maximum note area is unbounded. Finite caps are unsupported.

## Comments

Body comments can cross paragraphs and tables. Repeats get separate IDs and bodies. Paragraphs
and lists keep supported spans, links, bookmarks, fields and pictures, with formatting fixed at
conversion. Threads require plain bodies and top-level paragraph or qualified cell anchors.

| Form | Supported anchors |
| --- | --- |
| Standalone | A resolved comment needs one unique anchor. Absent/false resolution stays open. |
| Same point or enclosing reply | A named root and up to three immediate unnamed replies at one point, all open or all resolved. One reply can enclose the named root's plain range. |
| Shared edge | One open named root and reply share an edge. Direct text extends the longer range. |
| Separate replies | Up to eight open named replies inside one open named root, or two named replies with exactly one resolved in mode 15. Direct text separates replies and fills root-only edges. |
| Shared range | Two to eight replies. Root starts first or last, ends follow start order or reverse. Two replies allow up to two direct text-only spans or one direct tab between plain text. Larger threads use plain text. |
| Table cell | Direct paragraph of an unmerged, unrepeated top-level body cell. Up to three same-point replies, first optionally named. Up to three shared-range replies keep the ordering above and at most two text-only spans. Two replies allow two tabs. Three allow one tab or an all-open manual break. Text surrounds controls and separates two tabs. |

Replies name the root and share its resolution, except for the mixed two-reply and plain four-reply
profiles. Resolved body threads require a table-free layout, ordinarily mode 15 with justified
shrinking. Mixed four-reply ranges also allow mode 14 without external leading, shrinking, lists,
regions, page sequences or page-wide notes. Drawings, positive hyphenation zones, deferred list
tabs, page-start spacing and other reply or resolution profiles need permission.

Authors and initials allow 255 and nine UTF-16 units. Missing authors are empty. Dates require
positive four-digit years. Hour 24 rolls to midnight with the fraction and offset. Invalid values
fail. Range names are unique within each story. Points can share names. Unmatched ends are ignored.
Repeated starts may become points. Extra ends warn and are omitted. Anchors in notes, headers,
footers, frames or comments, unmapped blocks, box geometry, initially open boxes and date captions
need permission.

In ordinary inline body deletions, a historical Writer start helper cannot have a live annotation
or reference.

| Deleted anchor | Supported profiles |
| --- | --- |
| Contained | One strictly interior point/range or two points separated by text. A range starting at an obsolete Writer bookmark can have one separate point on either side. |
| Crossing | A once-used deletion can hold a Writer range start with an end in the same live paragraph. Two ranges can share one start with distinct ends. Two deletions can each hold a start if the first range ends before the second deletion. One crossing range can coexist with one or two separated interior points. |

Crossing helpers can sit between two direct text-only spans. Starts can be direct or in an
annotation-only span, with surviving text in a separate span before the direct end. Other
boundaries/mixed content need permission. Acceptance drops contained comments and keeps crossing
ranges. Rejection restores contained anchors and crossing starts by name.

A point within styled deleted text needs permission. Word keeps one review action. Writer can
split it and leave some text and the point pending after acceptance. An interior range in a
once-used deletion can span up to four named text-only spans, including a start-only span. Its
helper must be unused. Recording needs permission. Removing the pending comment and reopening in
Writer can recreate a point and split the deletion.

## Tracked changes

Body/note insertions and paragraph deletions stay editable. Changed marks keep joins and breaks,
including repeated cells. Deletions keep supported spans, links, fields and PNG/JPEG/SVG.
Authors are required. Editors can add a caret paragraph to empty stories. [Author and date limits](#comments)

### Stacked changes

Rejecting a once-used inline deletion restores content for separate review of an earlier insertion.

| Location | Content retained |
| --- | --- |
| Body or surviving note | Plain text, complete bookmark ranges, named spans, direct web and live bookmark links. One range can wrap one or two named spans. Mixed spans require nonblank text. One named note span can include word spaces or one inner manual break. |
| Ordinary paragraph in an unmerged, unrepeated top-level body cell | Plain text or up to two adjacent nonblank named spans. |

Other attachments need loss permission. With permission, a hyperlink containing only three
revision markers keeps the deleted link and both attributions when destinations/styles match.
Plain text, spaces and sibling named spans survive. An interior deletion point can have live
named spans at both edges and a direct tab/break in history. Word can split prior insertion review.
Writer can extend links on acceptance, truncate destinations or flatten restored note styles.

Formatting can retain an earlier insertion with a resolved prior text style. Missing styles fail.
A once-used deletion can retain one styled fragment between adjacent reviews matching prior style,
author and date. Writer rejection restores text with review pending. Other attachments need
permission. Character formatting can create separate run and mark revisions.

### Structure and stories

| Change | Editable scope |
| --- | --- |
| Paragraphs | One leading, once-used deletion across two plain body paragraphs. First and empty join use survivor style. Second may differ in named alignment, left indent and spacing before, or only in positive trailing indent when survivor's is zero. Three paragraphs can keep two independent interiors. Longer deletions keep first and join style, with only positive named side indents where the survivor is zero (LTR for leading). |
| Moves | One plain body paragraph crosses a neighbor. Source point and complete destination share identity, text and attribution. Both use Default or Writer Standard and at most 512 printable ASCII characters with single spaces and an empty same-style join. An upward move can keep a separate insertion after surviving text. Other moves need permission. |
| Rows | Unmerged, unrepeated nonheader body rows, shared attribution and `loext:text-changes-only=false`. Deletion needs one plain deleted paragraph per cell. Insertion needs terminal U+200D in the first cell and at most one plain insertion per other cell. Other cases retain supported text history with permission. |
| Numbered items | Plain middle top-level decimal item with period, same-style item and empty join, change at next plain item. Rejection restores contiguous plain same-style counters until restart/end, optionally through one explicit backward continuation to a matching root list. Qualified historical restarts keep separate review. Other restarts keep surrounding counters. Nested lists, overlaps, unresolved continuations and incompatible changes need permission. |
| Page stories | Ordinary visible default, first and even headers/footers retain local changes and marks. See [recording policy](#recording-and-fallback). |

### Anchors in deletions

Inline ordinary body deletions keep static string getters in plain text/direct named spans.
Once-used deletions keep contained bookmark points/ranges, including overlaps and nesting.
Word can show empty pending ranges or retain boundary points after acceptance. Dangling references,
crossings and other variable bindings need permission.

In ordinary surviving notes, inline deletions keep bookmarks across plain text and adjacent or
separated named text-only spans. Repeated styles follow the same edits. Disjoint outer ranges need
nonblank plain deleted text between them and beyond at least one edge. Each can enclose one strictly
nested range if nonblank plain deleted text remains at both edges.
One outer range can enclose separated leaves, nested branches, or both. The same
mixture can occur inside a branch. A single-child chain inside a branch must lead to
separated siblings. Enclosing ranges need nonblank plain deleted text at both edges
and between siblings.
A sole edge range can include plain text around one named span if nonblank plain deleted text
remains beyond the opposite edge. Acceptance removes the ranges. Rejection restores them.

Restored text can follow named color and opacity, including transparent or unspecified opacity.
Plain named descendants can inherit paragraph paint. A selected style and its named parent can
own side and fixed first-line indents together or separately. Indents stay independent of paint.
Direct run paint wins.

With permission, once-used inline body deletions keep notes in plain text or direct named spans.
One span can keep direct formatting around an anchor with its own reference style. References, bodies
and text share one review.

| Restored note feature | Behavior |
| --- | --- |
| Lists and tables | Named lists, unnumbered continuations, restarts and nine inherited levels. Word restores direct rows and unmerged text cells. Writer can drop tables. |
| Text and fields | Two named-span levels, spaces, tabs, breaks, direct HTTP(S)/retained bookmark links, live body bookmark text references and document-wide getters. Word keeps direct surviving-note citations live. Writer can keep only caches. Direct decimal page counts update with pagination. Word can save a provisional count. Unresolved/formula values use caches. |
| Pictures | Inline PNG/JPEG/SVG retain editable dimensions and note-local relationships, with a following raster alternative for SVG. |
| Marks | One to ten UTF-16 units without whitespace/controls. Word can count pending automatic notes. Writer can lose ODT custom marks on reopen or store separate DOCX text. Ambiguous placeholders use caches with permission. |

A plain deletion can keep one interior point comment and one static string getter in either
order. Word can retain the cache after a variable edit and rejection. Writer can split the review.

### Recording and fallback

`text:track-changes` defaults to true and markup to visible. An empty `RedlineProtectionKey`
leaves tracking unlocked. A nonempty key retains unlocked recording with permission.
[`ShowRedlineChanges`](#editing-view-and-saved-state)

Word records changes document-wide. Conflicting page-story settings and unsupported secondary-story
declarations need permission. A recording conflict preserves mapped history.

Balance ranges within a story. Undeclared marks are ignored. Crossing repeats, overlapping,
empty or unattached changes, and unqualified formatting or histories need permission.
[Supported comment profiles](#comments)

## Fields, properties and indexes

### Fields

Fixed fields lock and others request recalculation. Invalid flags, types and character-only
markup fail. Manual `FieldAutoUpdate` keeps body caches for bookmark text, simple variables,
sequences and references, and is inactive without eligible fields. Automatic editing refresh,
secondary stories and manual refresh with live pagination/metadata need permission.

| Source | Mapping and limits |
| --- | --- |
| Pages | `PAGE`, `NUMPAGES` and numbering switches. Adjacent/adjusted pages use diagnosed caches. |
| Bookmark and note references | `REF`, `PAGEREF`, `NOTEREF` bind text, citation, page or direction, including forward references. Missing targets and unsupported formats use diagnosed caches. |
| Date and time | `DATE` and `TIME` keep scoped Gregorian pictures, language and color. |
| Metadata | Built-ins or `DOCPROPERTY` keep fixed/live state and caches even without `meta.xml`. [Document properties](properties.md) |
| String variables | Body literal `SET` binds display and getter `REF` through edits. Static user strings use `docVars` with cross-story `DOCVARIABLE` getters. |
| Sequence | `SEQ` supports ODF/OpenOffice increments, repeats and nonnegative Arabic/Roman/Latin resets. Bookmarks, `REF` and `PAGEREF` bind named value, page and direction. |

Page/reference fields work in body and secondary stories, spans, links, lists, cells and notes.
Repeated IDs warn and use the first. Gregorian pictures cover two/four-digit years, numeric/named
months, days, weekdays, hours, minutes, seconds and AM/PM. Typed values and caches remain separate.
Adjustments, non-Gregorian calendars, elapsed/fractional seconds, automatic ordering,
conditional styles and apostrophes use caches.

Hidden setters and case-safe aliases bind. Updates in omitted structures/outside the body
invalidate definitions. Missing/duplicate declarations and type conflicts fail. Computed,
numeric/temporal variables, chapter sequences/projections, caption projections, interactive
inputs and simple getters before assignment/outside the body use caches.

### Tables of contents

- **Selection.** Document-wide TOCs select headings, styles or both. Heading fields keep bounds
  and links. Style selection includes automatic and contextual variants. Mixed selection needs
  matching native levels within depth. A heading selected twice uses outline level. Disabled
  selectors are inactive. Word's 255-character argument uses its list separator.
- **Templates.** Keep links, dotted right-edge numbers and one contiguous number-free range.
  Compatible outlines allow decimal chapter numbers plus space. Generated styles inherit formatting
  and tabs. Custom stops need one dotted right tab in the first saved entry to regenerate numbers.
  Unsaved Contents styles derive from Writer Index in 5 mm steps. Unsaved Index Link is a plain link.
  Declared styles keep formatting.
- **Saved content.** Titles sit outside clean unlocked fields. Text, styling, tabs, links, nested
  fields and stale entries stay editable. Nested fields start clean. Empty caches use one-twip
  carriers. Indexes follow section protection.
- **Loss policy.** Unknown templates/types, style classes, ambiguous names, Normal, unstyled
  paragraphs, secondary-story styles, marks, chapter scope, margin-relative tabs, conflicting
  styles and levels beyond depth/nine need permission. So do nested/secondary-story/cell indexes,
  non-paragraph caches and nonempty creation titles. Unsupported generators can keep caches as
  ordinary content.

## Loss policy and working set

**With `AllowLossy`, unknown elements can lose their entire subtree, including cached text.**
Recognized author, sender, file, template, sheet, chapter, page-continuation and database fields
keep valid literal caches and formatting with a warning. Fixed flags and character-only content
must be valid. Other embedded objects, live user-context/database fields and general computed
dataflow remain unsupported.

See [failure outcomes](memory.md#streams-and-outcomes), [working sets](memory.md#what-the-library-admits),
[delivery checks](qualification.md) and [reference evidence](conversion-baseline.md#report-separate-evidence-levels).
