# Text-document conversion: ODT → DOCX

Use `TextDocumentConverter.ConvertAsync` for ODT. Permission means using `AllowLossy`.
[Usage](../README.md#use-the-library) · [Loss handling](../README.md#loss-handling) · [Package and stream contract](memory.md#streams-and-outcomes)

[Settings](#document-settings) · [Text and styles](#text-styles-and-navigation) ·
[Tables](#tables) · [Pages and stories](#pages-and-sections) · [Comments](#comments) ·
[Tracked changes](#tracked-changes) · [Fields and indexes](#fields-properties-and-indexes)

## Document settings

`settings.xml` rejects malformed or duplicate values. Flags are Booleans.
`PrinterIndependentLayout` is a string and `CharacterCompressionType` is a short. Signed
32-bit revision IDs sort as unsigned. Changing a required setting value needs permission.

### Editing, view and saved state

| Setting | Mapping and limits |
| --- | --- |
| `InBrowseMode`, `ShowRedlineChanges`, `LoadReadonly` | Web/print view, revision visibility independent of recording/comments, and read-only recommendation. |
| `ProtectForm`, `ProtectBookmarks`, `ProtectFields` | Form and section protection, with other sections editable. Disabling protected sections or enabling separate bookmark/field protection needs permission. |
| `EmbedFonts`, `EmbedSystemFonts` | Independent preferences. `EmbedOnlyUsedFonts` must be false and `EmbedLatinScriptFonts`, `EmbedAsianScriptFonts` and `EmbedComplexScriptFonts` true. See the [font profile](#text-styles-and-navigation). |
| `RsidRoot`, `Rsid`, view area | Root/session IDs and four signed 64-bit zeros. Zero IDs, sessions before root, Writer run/paragraph markers and nonzero/incomplete rectangles need permission. |
| Labels, master documents, database | Ordinary editing with `IsLabelDocument=false` and inactive `SaveGlobalDocumentLinks`. Synchronized labels and enabled `text:global` need permission. Master packages fail. Database names/commands are empty and command type zero. `EmptyDbFieldHidesPara` needs display fields to take effect. Lossy output keeps caches and paragraphs. |

See [editor identity and save versions](properties.md#editor-save-settings).

### Typography, paragraphs and tables

| Setting | Mapping and limits |
| --- | --- |
| `AddExternalLeading`, `UnxForceZeroExtLeading` | `noLeading` inverts `AddExternalLeading`. Forced zero with active leading needs permission. |
| `MsWordUlTrailSpace`, `MsWordCompTrailingBlanks` | Trailing-space underline and alignment. The second needs permission when false. |
| `DoNotJustifyLinesWithManualBreak`, `JustifyLinesWithShrinking` | Suppress justification at manual breaks or use mode 15 shrinking. Conflicts preserve alignment with permission. |
| `UseVariableWidthNBSP`, `IsKernAsianPunctuation`, `CharacterCompressionType`, `BalanceSpacesAndIdeographicSpaces` | Variable NBSP width needs permission. Punctuation kerning needs run kerning. Compression 0–2 selects none, punctuation, or punctuation and kana. Half/full-width balancing is native. Writer ignores the kerning and compression controls. |
| `AddParaTableSpacing`, `HeaderSpacingBelowLastPara` | Sum adjacent margins or use the larger. The second flag adds leading above 100% to the final non-table header/footer's after-margin. Otherwise clear it. Direct spacing preserves named margins. Unresolved leading needs permission. |
| `AddParaTableSpacingAtStart`, `AddParaSpacingToTableCells`, `AddParaLineSpacingToTableCells` | True at supported page, column and story starts or, for cell flags, cell bottoms. False needs permission. |
| `UseFormerLineSpacing`, `PropLineSpacingShrinksFirstLine` | False/true uses native proportions. |
| `IgnoreTabsAndBlanksForLineCalculation` | Inactive on uniform Latin lines or without affected whitespace. Breaks separate checks. Objects or opaque content need permission. Whitespace and formatting survive. |
| `IgnoreHiddenCharsForLineCalculation` | True for ordinary mixed lines. Either value if hidden metrics fit visible or blank lines. Other metrics and fully hidden paragraphs need permission. |
| `TabsRelativeToIndent`, `AlignTabStopPosition` | Legacy origin if no ODF default. Native center/right tabs need the second flag true. False needs permission. |
| `IgnoreFirstLineIndentInNumbering` | True ignores numbered first-line offsets. Writer defaults to true if both this and `ConsiderTextWrapOnObjPos` are absent. |
| `ApplyParagraphMarkFormatToNumbering`, `DoNotResetParaAttrsForNumFont` | True/false let marks format labels. Conflicts with the first off or inherited decorations need permission. |
| `ListLabelAlignmentIgnoresDirection` | False mirrors alignment. True or recognized older files omitting it keep physical alignment. Mixed directions use relative alignment with permission. |
| `MinRowHeightInclBorder`, `AdjustTableLineHeightsToGridHeight` | The first is inactive on automatic rows. True uses fixed/minimum sizing with supported borders. Affected false rows or incompatible edges need permission. The second snaps heights to grid. |
| `CollapseEmptyCellPara`, `TableRowKeep` | True collapses trailing empties after nested content and uses row keeps in ordinary body tables, respectively. False collapse, first-cell keep with row keeps off, nested tables, cell sections and secondary stories need permission. Paragraph keeps survive. |
| `InvertBorderSpacing`, `DropCapPunctuation` | False/absent adds side borders, padding and shadows to paragraph indents. True keeps authored indents. Cell borders are independent. Active drop-cap punctuation needs permission. |
| `UseOldPrinterMetrics`, `OutlineLevelYieldsNumbering` | Either Boolean. Writer ignores both in DOCX. |

### Printing and refresh

| Setting | Mapping and limits |
| --- | --- |
| `PrinterIndependentLayout` | `disabled` uses printer metrics. `high-resolution` and `low-resolution` use device independence. Low warns. |
| Printer defaults | Empty `PrinterName`, `PrinterSetup`, `PrintFaxName`. True `AllowPrintJobCancel`, `PrintTables`, `PrintLeftPages`, `PrintRightPages`. False `PrinterPaperFromSetup`, `PrintPaperFromSetup`, `PrintReversed`, `PrintProspect`, `PrintProspectRTL`. |
| `PrintDrawings`, `PrintGraphics`, `PrintAnnotationMode` | Later drawing alias wins. False keeps editable objects with permission. Modes 0–3 are inactive without comments. Other modes or comments use Word markup preferences with permission. |
| `PrintHiddenText`, `PrintEmptyPages` | Defaults false/true. Hidden printing with relevant styles/fields or suppressing parity/restart blanks needs permission. |
| `PrintBlackFonts`, `PrintControls`, `PrintTextPlaceholder` | Defaults false/true/false. Forced black, form controls and placeholders need permission. Opposite control or placeholder flags need permission when that content occurs. |
| `ContinuousEndnotes` | See [endnote flow](#footnotes-and-endnotes). |
| `FieldAutoUpdate` | See [field refresh](#fields). |
| `ChartAutoUpdate`, `LinkUpdateMode` | Chart refresh applies to charts. Link modes 0–3 are accepted. Writer uses its profile link policy. Charts or linked sections keep supported previews or caches with permission. |

### Drawing layout

| Setting | Mapping and limits |
| --- | --- |
| Floating frames, `UseFormerObjectPositioning` | Legacy modes shift the origin. Mode 15 retains it. False uses modern spacing. Offset mismatches, negative mode 15 paragraph offsets, conflicts beside wrapped frames/tables and legacy positioning from paragraph tops/middles need permission. |
| `ConsiderTextWrapOnObjPos`, `ForceTopAlignmentInCellWithFloatingAnchor` | Inactive inline or with unbounded wrap-through. With influence, mode 14 keeps confined paragraph-relative alignment in aligned body cells with square wrap, or wrap-through with the force flag. Influence off or wrap-through gives top-level tables flow-constrained placement. Outside overlaps, incompatible modes and mode 15 conflicts need permission. Cell alignment survives. |
| `UseFormerTextWrapping` | Legacy floating wraps use native wrapping with permission. See [dynamic picture wrapping](#pictures). |
| `MsWordCompMinLineHeightByFly`, `ClipAsCharacterAnchoredWriterFlyFrames`, `ClippedPictures` | Inline drawings use native height with permission. Element anchors win. Still images and inline pictures keep dimensions. Clipped inline frames keep widths with permission. Possible floating animations or placeholders need permission. |
| `DoNotCaptureDrawObjsOnPage`, `DisableOffPagePositioning` | Capture inactive inline or page-anchored. Omission enables it with declared wrap influence or in LibreOffice files without configuration. Other Writer configurations default to unbounded placement. The second flag keeps free wrap-through body offsets. Capture after edits, constrained page positions, unconstrained character origins, unqualified stories and unbounded mode 15 cell anchors need permission. |
| `BackgroundParaOverDrawings`, `SubtractFlysAnchoredAtFlys`, `PaintHellOverHeaderFooter` | True background shading uses Word paint order. False/absent over behind-text drawings needs permission. Cells receive table/row fills. Floating clipping, frames outside ordinary inline body content and behind-text drawings with active populated headers/footers need permission. |
| `MathBaselineAlignment` | Inactive without formulas. With permission, linked and inline [equations](#equations) use Word alignment. |

## Text, styles and navigation

### Inline text and annotations

Paragraph order, empty paragraphs, Unicode and nested spans survive. XML whitespace collapses.
Explicit spaces, tabs and breaks stay significant. `loext:marker-style-name` formats the mark
independently. List-level formatting takes precedence. Numbered mark positions, unmatched bullet
weight/posture and struck automatic list tabs need permission.

| Feature | Mapping and limits |
| --- | --- |
| Ruby | Styled, aligned guide above the base. With permission, below-base moves above, one Han character may retain right-side Bopomofo with different spacing, and tabs alongside characters can shift the guide. Characterless tabbed bases and unsupported links, fields, breaks or nested ruby lose it. |
| Two-line text | Word mode 14+ groups adjacent runs without brackets or with matching `()`, `[]`, `<>` or `{}`. Unbound East Asian face uses Latin. Other brackets are omitted with permission. Word displays unbroken Latin words/digits on one reduced line. |
| Kumimoji | Up to five leading Han, kana, Bopomofo or fullwidth Latin letters/digits at one size. Unmapped glyphs, markup or incompatible tracking/placement keep ordinary text with permission. |
| Visibility | `text:display` keeps editable hidden, visible, `condition` with `text:condition="none"`, and resets. Fields and sections have separate controls. |
| Case | `fo:font-variant` keeps normal/small caps. `fo:text-transform` keeps uppercase/reset for ordinary Latin, Greek, Cyrillic, Armenian and fullwidth letters, including Turkish dotted I. Sharp S, Georgian, ligatures and accented Greek in Greek runs fall outside the profile. Lowercase, capitalization, transforms with small caps and the 66% small-caps policy need permission. `SmallCapsPercentage66=false` uses Word's 80%. |
| Emphasis | `style:text-emphasize` keeps Asian-only filled circles above/below, hollow circles and accents above, and resets. Other marks and mixed-script label emphasis need permission. Writer can drop added filled circles. |
| Background | Text/paragraph RGB and transparent resets inherit independently of cell shading in body, headers, notes and labels. Images and `draw:fill` keep solid paint with permission. Writer can ignore a transparent automatic child reset over a colored parent. |
| Opacity | `loext:opacity` and `draw:opacity` use Word 2010 text fill, mode 14, 0–100% in 0.001% steps. At 0%, RGB is invisible and automatic color stays opaque. Opacity-only styles bind at use. Labels need bound foreground. Opaque automatic text adapts without outlines. Editors can ignore partial opacity, freeze automatic paint or reset opacity after color edits. |
| Relief, outline and shadow | Editable emboss, engraving, outline/reset and one `fo:text-shadow` with sRGB/resolved foreground, signed offsets and optional blur. Opacity overrides relief but keeps an outline. Otherwise relief overrides outline/shadow. Conflicts need permission. Retains the first stacked shadow and supplied sRGB. Unresolved automatic foreground uses black. Relative/device offsets and system colors are omitted. Writer uses a preset shadow. |

### Styles and fonts

Named parents resolve by family. Automatic styles and aliases resolve by part, with
`styles.xml` font aliases also visible in `content.xml`. Missing references, duplicates
and parent cycles fail.

- **Next paragraph.** Named links can point forward, form cycles or point to themselves.
  Omission repeats the style. Automatic styles inherit the common parent's link. Explicit
  automatic or nonparagraph links need permission.
- **Formatting.** Named paragraphs retain parents and vertical margins, including local
  margin overrides and resets. Most other properties resolve during conversion.
- **Names.** Word accepts 1–253 UTF-16 units, excluding surrounding whitespace, tabs,
  carriage returns and ASCII commas. A matching key or first declaration reserves
  the name. Invalid or colliding names use generated labels with permission. Captions
  keep authored names.

Canonical Writer Heading, List, Caption and Index use native identities. Qualified Text
body based on Standard uses Body Text in paragraphs, next links and TOCs. Empty Standard
can use Normal with qualified default geometry and no competing name or TOC. Zero default
margins allow 100% line height. Name conflicts, contextual spacing, automatic children and
ambiguous order need permission. With permission, ordinary Writer 26.8 defaults, matching
Heading and Body Text parents and an unused unnumbered outline expose more native styles.
Competing names retain their roles.

| Writer style | Qualified editable behavior |
| --- | --- |
| Heading 1–9, Title, Subtitle | Inherit Heading face and retain local level, size and spacing. Applied unnumbered headings and centered titles/subtitles inherit Western face in unstyled text. |
| Quotations | Native Normal parent, equal side insets and local spacing. Unstyled text without local run formatting inherits Western face and absolute size. |
| First Line Indent, Text Body Indent | Body Text First Indent and Body Text Indent retain native parents and indents and inherit typography and spacing. Unstyled Text body indent inherits Western face. Writer can preserve initial vertical margins after editing Body Text and reopening. |
| Hanging Indent, Preformatted Text | Existing Hanging Indent follows one unled absolute left stop beyond the leading indent. Preformatted Text keeps Western face after reopening. |
| Standard and immediate bold-only automatic child | Inherit Western face, absolute complex size and Standard's pair kerning through Normal. Ordinary Standard also inherits East Asian face. Writer can retain the original East Asian face and Latin size for Han typed within a Latin run. |
| Caption, List, Numbering 123 | Caption follows parent face on existing and new paragraphs and keeps margins and line-number suppression. List follows Body Text face at first use and in unnumbered text. Numbering 123 follows it in first-level decimal paragraphs with numbering-only automatic styles. |

- **Font names.** Explicit script faces and overrides stay independent. Roman, swiss,
  modern, script, decorative and pitch hints map natively. Equal names merge hints.
  Conflicts retain the first with permission. System selection and unresolved families
  need permission. Exact unbound Writer duplicates and matching Asian/complex hints can share warnings.
- **Embedded fonts.** Static TrueType and CFF OpenType keep bytes, aliases, embedding and
  subset permissions, and up to four regular/bold/italic variants. Valid files can supply
  missing families, linking flags and maps. Descriptors, bounds and checksums must agree.
  Equal files share bindings, conflicts warn and unused fonts stay unbound. Variable and
  CFF2 fonts, collections, web fonts, unsupported descriptors and invalid families/maps
  are omitted. Editors can rewrite embedded fonts.

### Character and paragraph formatting

| Formatting | Supported subset |
| --- | --- |
| Runs | Latin, East Asian and complex faces/aliases. Sizes 1–1638 pt. Bold, italic, RGB/automatic color and resets. Effective faces, including equations, allow up to 31 UTF-16 units. |
| Placement | Superscript/subscript, percentage offsets, relative heights and baseline resets. |
| Paragraphs | LTR/RTL, alignment, spacing, indents, mixed-script autospace, keeps, paired widow/orphan counts and tabs. |
| Lengths | pt, in, cm, mm and pc, rounded to half-points or twips. |

Underlines use RGB or font color and bind fixed colors at use. Automatic and
bold single lines support solid, dot, dash, long dash, dot-dash, dot-dot-dash and
wave. Single solid can skip spaces. Double lines support solid and wave. Other
widths fall back to automatic. Named patterns and weights survive color resets.
Other combinations require permission.

Single or double solid strike inherits into runs and labels with automatic
weight, continuous spacing and font color. Other patterns, colors, widths,
word-only lines and replacement glyphs require permission. Text and line count
survive.

Paragraph borders support RGB solid, dotted, dashed and double strokes and
resets. Word rounds strokes to eighth-points and offsets to points. Insets over
31 pt, independent adjacent edges, different partial boxes and unbound vertical
padding require permission. Paragraph, cell and page double borders accept
explicit inner, gap and outer widths or equal/thin/thick presets. Physical
components set paragraph insets. Other double widths approximate equal widths
or generic width for pixels, with permission. Single strokes ignore components.

Black unblurred lower-right shadows require both offsets to match all four
single strokes. Other shadows are omitted with permission. Unsupported editor
widths retain their stored size with permission.

### Text flow

#### Indents and numbering

`style:auto-text-indent` uses one character for Japanese/Korean and two for other supported
languages. Resets restore inherited or explicit lengths. Font-relative mode requires absent
Writer configuration or `AutoFirstLineIndentDisregardLineSpace=true`. Line-spacing mode,
independent run formatting, opaque or numbered starts and drawing labels need permission.

Left decimal line numbers retain intervals 1–100 (default 5), positive offsets to 22 inches,
continuous/per-page counts and a named character style. `text:number-lines` inherits/resets
inclusion. Word treats zero offset as automatic. Lossy output rounds zero to one twip and
disables numbering for missing offsets. Local `text:line-number` restarts in enabled groups,
disabled configurations, other formats/margins, omitted empties, counted text boxes, separators
and role collisions need permission.

Qualified single sections retain dormant intervals/offsets. Clear Normal's suppression to
resume. Caption and Index stay excluded. Writer uses the default Western face, absolute
size and color with a positive offset and empty named Line style, or when resuming an implicit
dormant style. Other disabled cases resume with native defaults. Pagination and empty-paragraph
counts can vary.

#### Hyphenation

Automatic hyphenation inherits by paragraph and story. Resets and unused or generated paragraphs
are inactive. Writer defaults can affect inactive paragraphs and labels. Dictionaries determine breaks.

| Property | Supported values |
| --- | --- |
| `fo:hyphenation-ladder-count` | `no-limit` (default) or 1–65,535 consecutive lines. |
| `loext:hyphenation-no-caps` | Allow (default) or skip all-capital words. |
| `loext:hyphenation-zone` | `no-limit` or omission maps to native zero (Word uses 360 twips and omits it on save). Positive 1–31,680 twips needs mode 12 or 14. |
| Word mode 15 keeping | `fo:hyphenation-keep="auto"`, single-column `page`, and `loext:hyphenation-keep-type="column"` move the word. `loext:hyphenation-keep-line="false"` moves the line. Writer defaults to column keeping and moving the line. |

Character/table/label policies, unmapped limits, `HyphenateURLs` with active hyphenation,
and multicolumn page keeping need permission. Keeping overrides positive zones, disabled
leading and enabled page-start spacing. Text, links and native hyphenation survive.

#### Tabs

Custom sets replace inherited stops, including empty resets. Up to 64 records, including clears,
fit within ±22 inches after resolution. Stops default to the leading indent. Only paragraph
defaults set outer-margin origin (`text:relative-tab-stop-position`) and global interval
(`style:tab-stop-distance`). ODF 1.4 position wins over the legacy flag with a warning.
A default graphic `loext:tab-stop-distance="0"` uses the global interval.

| Editable stops | Requirements |
| --- | --- |
| Unindented LTR body | Unled/dot-led left, center and right stops through the owner, named child or plain named chain. Explicit outer-margin origin adds hyphen, underscore and middle-dot leaders. |
| Indented body, outer-margin origin | Positive leading indent on a non-root owner or immediate non-root parent. Local bold, italic or opaque color. Complete groups keep right and first-line indents live. Nonnegative overrides need three positive inherited indents. Hanging indents, incomplete overrides and replacements stay direct. |
| Note continuations | Three positive indents, unled outer-margin left stop and optional centered dot-led stop. Up to two plain named styles connect owners, or three for existing notes with pairs. Trailing and leading/first-line indents can have separate owners when both fit. Ordinary repeating successors inherit stops, indents and local properties on Return. |
| Local note overrides | Immediate children can own bold, italic or opaque color, including all three in plain Latin text without ancestor emphasis. Paired stops allow either or both first-line and trailing overrides at zero or above. First stop follows line start. Trailing overrides need both stops in one column. Near-edge centered text can shift. |
| Note height with tabs | On grid-free pages, fitting paired stops support immediate-child exact/minimum height with positive first-line or trailing indents. Both positive indents stay editable in Writer. Inline formatting or local height with zero indents stays direct. New-note repeating successors can inherit minimum height with local margins, one unled inherited left tab and three positive indents. |

Decimal tabs need authored `.` and explicit `en-US`. Word uses the host separator for tabs
and `decimalSymbol` for fields. Explicit dot, hyphen, underscore or middle-dot overrides line
style. Single solid, dotted and dashed lines use native leaders.
[Host separator](https://support.microsoft.com/en-gb/word/use-decimal-tabs-to-line-up-numbers-with-decimal-points) ·
[DOCX `decimalSymbol`](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.decimalsymbol)

Loss permission covers other delimiters, leaders, double lines, colors, widths, placements,
cell-default intervals, positive extensions, active zero intervals and shifted indent-relative
grids. It also covers `TabOverflow` on custom stops and `TabOverMargin` or `TabOverSpacing` on
all stops, including after edits. Tabs, stops and interval survive.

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

LTR/RTL inherit and reset (`page` selects LTR). Logical alignment follows direction and physical
edges stay fixed. Vertical, sideways or automatic direction and RTL objects need permission.
Named body inheritance generally needs a master-style group without a competing default.

| Alignment | Editable named profile |
| --- | --- |
| Center or physical right | Unindented LTR. Explicit LTR allows positive side margins if first line starts at/after the body edge. Center inherits direction, right keeps it explicit. |
| Center/right with spacing | Unindented explicit LTR with a plain child, or positive vertical margins without contextual spacing. Right needs a separate named left reset. Center needs unoverridden alignment. |
| Justify or physical left reset | Unindented LTR, plain child. A reset needs a qualified right ancestor. |
| Logical start/end | Unindented LTR/RTL chains. Automatic terminals retain explicit direction with paired margins and contextual spacing off. |

Keep With Next and Keep Together follow plain chains from one or two adjacent owners, including
a positive-left-only intermediate and later plain child application. One plain intermediate
can own either flag. Keep Together needs fixed height and widow control off. Overrides block
inheritance. Both flags and positive ancestor leading let the child own signed side or fixed
first-line/hanging indents, nonnegative paired margins and contextual spacing. Local 50–100%,
above-single, exact and minimum heights need no competing leading.

Named body/cell styles, top-margin-only automatic children and plain descendants keep editable
indents. Automatic paired margins can follow indirect chains. Explicit zero and parent-equal
values stay local.

| Body profile | Editable owners and conditions |
| --- | --- |
| Applied plain child with Keep Together | Immediate parent owns Western size and widow control, with equal counts of zero or two. Parent can own exact height, or minimum/above-single height if the child has signed nonzero trailing indent. |
| Local geometry | Child can own fixed hanging within positive leading from either style. With parent-owned leading, child can own trailing indent and optional fixed first-line offset or zero reset. |
| Split indent owners | Positive leading and signed nonzero trailing pass through plain named intermediates. An intermediate may own trailing and the used child fixed first-line offset. With a minimum-height ancestor, one intermediate can own both sides. A negative leading indent pairs with a positive fixed first-line offset or a zero reset of the intermediate’s positive offset. With the positive offset, a Keep Together child can own a distinct minimum or fixed height while the ancestor controls widow behavior and size and the intermediate controls both sides. With a positive leading indent, a hanging offset stays within the leading indent. Qualified descendants retain local geometry, ratios, size and widow overrides. Contextual paragraphs in hanging, minimum and proportional profiles use authored styles directly. |
| Automatic first line | Plain text and face-only spans inherit Western size from an explicit owner or Normal-bound default, including contextual siblings if no authored Normal. Font-relative Latin indents follow a size-owning root through up to two named descendants. A named descendant can turn automatic indent off and keep fixed first-line/hanging geometry. DOCX keeps character units. Direct run size survives later style application and can change editor geometry. Writer reopens with its automatic switch off. |
| Fixed sides with live size | Positive leading on root, signed trailing on child. A plain grandchild or one with a fixed first-line reset keeps these editable. |

- **Direct margins.** Keep the named style and its inherited widow, size, indent and
  line-height owners. Both direct margins can be positive when each differs from its
  positive named value. One distinct positive margin needs explicit zeros on the other side.
- **Contextual siblings.** A named widow-control child with paired nonnegative margins
  can keep contextual spacing and fixed first-line offset with separate leading/trailing
  owners. A body automatic sibling with only paired nonnegative margins and explicit
  contextual spacing can share that style while keeping its local margins and flag.
  Competing siblings, same-group resets and next links can require a separate style.
- **Resave.** Word can drop direct margins saved at equality with the named values and the
  direct contextual flag. Writer can fix terminal paragraph spacing.

See [editable cell indents](#tables) for the table profiles.

Named and automatic styles inherit top, middle and baseline character alignment. Bottom and
explicit automatic use inherited alignment with permission. Widow and orphan counts inherit
separately. Paired twos enable control, paired zeros or ones disable it, and other pairs keep
inherited control with permission. Contextual spacing on adjoining paragraphs suppresses
margins when they share a style or named parent. Local margins, resets and run/mark formats
take precedence. Conditional styles are unsupported.

| Height | Editable inheritance |
| --- | --- |
| Fixed and proportional body | Named or top-margin-only automatic styles retain fixed, 50–100% and above-single. Automatic paired margins retain fixed height and above-single with contextual spacing off. |
| Fixed named descendants | Plain body master-group descendants, including later application and paired margins with contextual spacing off. |
| Fixed cells | Fixed width, single section, no grid. Named, plain child or immediate child with positive top, zero bottom and contextual spacing off. One intermediate may own an override/reset. Other local overrides stay direct. Automatic widths mask edits with direct height/contextual spacing. |
| Minimum | Named styles in single-section grid-free body, including one or two links with editable intermediate in master-style groups. Named children qualify in active auto-height default headers/footers without a separate gap. |
| Fixed drawings | Fixed run-through frames need explicit paragraph offsets. Bottom-to-baseline inline frames allow automatic paired margins with contextual spacing off, normal spacing and zero margins/offsets. Top-to-baseline needs four explicit zero margins and an unraised Word run. |

Explicit `fo:line-height` overrides inherited minima and extra leading. Word may drop
parent-equal alignment, keeps or heights on save. Proportions round to 1/240 line and
lengths to twips. Heights outside positive native units fail with `UnsupportedInput`
and `FormatLimit`. Standalone zero `style:line-spacing` resets to normal. Other extra leading,
pixels, font-independent spacing, and minimum plus leading need permission. Writer can clamp
below 50%.

Blank paragraphs and trailing empty lines use mark metrics in Word. Different default fonts,
break/whitespace formats and joins across incompatible properties or sections need permission.
Breaks, whitespace, formatting and hidden marks stay editable.

### Links and bookmarks

| Feature | Mapping and limits |
| --- | --- |
| Links | Keep labels, formatting, whitespace, tooltips, frames and supported on-request, new and replace behavior. Relative links leaving the package rebase without opening targets. Word's Hyperlink style carries opaque color and single underline on ordinary Writer Internet Link body links. Explicit paint stays local. Tooltips over 260 characters and frames over 255 warn and are omitted. |
| Bookmarks | Points and ranges support forward links, overlaps and cross-paragraph ranges within one story. Safe unique ASCII names up to 40 characters survive. Other names are replaced and internal links updated. External deep links need the new name. Self-links target document start. Duplicate or unbalanced IDs fail. |
| Label fallback | Unmapped package/object/heading fragments, XML-ID/RDF semantics, named anchors, automatic activation and visited styles keep labels with permission. |

## Lists, headings and tables

### Lists

Nine levels retain starts, restarts, headers, multi-paragraph items, implicit
ancestors and explicit continuations across gaps. The first direct paragraph
advances numbering. Named and automatic scopes retain inheritance and local
font aliases. Active levels above nine and counter overflow fail. Extra
definitions and names over 253 UTF-16 units require permission. Shortening
preserves bindings, counters, commas and character boundaries.

Decimals, repeated Latin letters (a…z, aa, bb…), Roman numerals, suppressed labels
and Unicode bullets keep modern alignment, indents, margins, tabs, separators and
fonts or legacy minimum distance. Mixed-direction physical alignment and first-line
offsets with reserved label space need permission.

| Setting | Mapping and limits |
| --- | --- |
| `NoNumberingShowFollowBy` | Keeps empty-label separators. |
| `TabAtLeftIndentForParagraphsInList=true` | Enables hanging indent and the list stop. Writer-skipped stops in Word mode 15 and tabs between inner/list stops with the indent stop off need permission. Authored tabs survive. |
| `number:num-list-format` | Literals and reordered or repeated placeholders. `style:num-list-format-name` overrides legacy affixes and display level. Declaring part wins. Suppressed counters and references above the current level contribute no number. Numeric bullet placeholders and literal percent-digit sequences need permission. |
| `loext:num-list-format` | `%1%`–`%9%` replaces affixes. Suppression keeps inferred outer affixes and drops ancestor literals through the next percent sign. Missing levels warn and stay literal. Trailing suppressed references, conflicting names and inline bullet formats need permission. Named format or bullet wins. Word can drop repeated current-level placeholders. |

Literals can replace missing ancestors and leave the current counter live.
Word can truncate after 31 UTF-16 positions (one per placeholder), read
references above nine literally or drop line feeds. These cases and
`UnbreakableNumberings=false` require permission. Writer can wrap by default.

Affixed and supplementary-plane bullets use constant templates. Sized embedded
PNG/JPEG bullets stay editable with permission. Other images, synchronized
letters (aa, ab, …), consecutive counters across levels, item overrides,
numbered paragraphs, non-100% bullet sizes and percent affixes require
permission. Item text survives.

### Headings

Levels 1–9 share outline and heading-style counters. With `UseOldNumbering`
omitted or true, missing ancestors display start minus one and first headings
use start. Otherwise missing ancestors consume initial values. Higher headings
reset lower levels. Suppression preserves counts, restarts use the specified
value or zero, and nested headings leave list counts intact.

Defaults keep outline metadata while existing body paragraphs suppress inherited
levels. With permission, unused canonical Writer 26.8 Heading 10 keeps its named
formatting at body-text level. Active or inherited use and headings above nine
fail. Extra definitions require permission. Heading IDs, conditional styles and
broader heading references are outside the profile.

### Tables

- **Structure.** Up to 63 columns, rectangular merges, unmerged repeats, nesting,
  paragraphs and lists. Overlaps, out-of-grid merges, missing covered cells and
  vertical merges in repeats fail. Missing trailing cells become empty. Duplicate
  XML IDs warn and use the first.
- **Styles and layout.** Resolve parent, row, column and family styles. Local
  text wins and names become captions. Editable layout includes widths, weighted
  fixed columns, both alignment axes, indents, heights, splits, contiguous leading
  headers, fills, padding and borders. Fixed and minimum heights inherit separately.
  Optimal rows grow from minima. Heights max out at 31,680 twips and fixed heights
  round to at least one.
- **Named tabs and indents.** Fitting tabs stay live in fixed-width, left-aligned
  body cells or centered tables with multiple absolute columns that fit the body.
  Immediate children can keep bold, italic or opaque color. Editable indents
  require top-level fixed-width tables, nonnegative left and zero right insets.
  One column allows left or center alignment. Multiple positive absolute columns
  allow center, or left/right in single-column flow. Fallback, repeats, headers,
  merges, explicit row heights and vertical center/bottom alignment keep direct
  formatting.
- **Vertical text.** With permission, direct `tb-rl` maps to editable `tbRlV` in
  unmerged, unrepeated, top-aligned cells with fixed row heights. The body table
  must be left-aligned with fixed width, multiple absolute columns and collapsed
  borders. Geometry can differ and Writer can save `tbRl`, changing glyph
  orientation in Word. Other cases lose direction.
- **Borders.** The wider exact-decimal edge owns a collapsed pair before rounding.
  Excess precision fails. Explicit sides override shorthand. Generic
  [double borders](#character-and-paragraph-formatting) use 0.25–12 pt strokes and
  gaps unless components are set. Word can draw competing partial borders
  separately. Ownerless merge segments keep source borders with permission.

Separate borders, formulas and types, covered-cell content and styles,
noncontiguous headers and weights without total width require permission.

## Pictures, pages and stories

### Pictures

Manifest PNG, JPEG and SVG retain their bytes, including unused images. Package IRIs allow
escapes and dot segments. Missing or malformed members fail. SVG validation resolves no external
resources. The first supported variant wins, with a following PNG/JPEG fallback for Office 2019+ SVG.

| Effect | Mapping and limits |
| --- | --- |
| Anchors and wrap | Inline, paragraph, character and page anchors retain fixed geometry, reference areas, stacking, mirrors, metadata and whole-image links. Square, top-bottom and run-through wrap keep unlimited counts. Finite counts need permission. Repeats get unique IDs. Standalone frames use the first paragraph or a one-twip carrier on page one. Later frames need explicit page sequences. With permission, dynamic wrap uses two-sided square wrap and `SurroundTextWrapSmall`. A nonnegative `style:wrap-dynamic-threshold` requires dynamic wrap. |
| Size | Missing dimensions can use PNG/JFIF density or 96 dpi and intrinsic ratio. SVG-only frames without both dimensions are omitted. Nonpositive `ImagePreferredDPI` uses Word's insertion size. Positive values need permission and leave existing sizes intact. |
| Shift and opacity | Baseline plus text shift within ±22 inches. Inherited opacity multiplies pixel alpha at 0–100% in 0.001% steps. |
| Raster color | Standard mode, 100% gamma, zero adjustments and inversion off. With permission, a fixed ungrouped paragraph-anchored body picture keeps editable watermark brightness and contrast from a direct unparented style. The PNG must be opaque 8-bit RGB and free of ancillary chunks, interlace, crop, transforms and conflicting effects. Other adjustments need permission. |
| Crop | Signed physical insets to 0.001% and `auto` reset for density-tagged PNG/JPEG without EXIF. Empty crops fail. SVG, missing density or EXIF lose cropping with permission. |
| Transform | Ordered translation/rotation for fixed run-through pictures with page-relative offsets. Other anchors, grouping, scale or shear need permission. |
| Shadow | `draw:shadow` inherits visibility, RGB, opacity and signed offsets. Visible shadows need color and both offsets. Inline flow reserves extents when both opacities are nonzero. Blur and `style:shadow` need permission. |
| Wrap contour | One implicitly closed polygon or straight path within a fixed floating raster's original pixel or density-based bounds. Outside/full wrap keeps the side. Crop, mirrors, regeneration, curves, multiple rings and unsupported anchors lose contours with permission. `NoClippingWithWrapPolygon=true` disables paint clipping. |

External/base64 media, picture text, frame objects and conditional mirrors need permission.
EXIF orientation and color management are unsupported.

### Shapes and text frames

Word 2010+ edits square and rounded rectangles, full circles and ellipses, straight lines and
enhanced rectangles with full rectangular paths, text areas and standard connection sites.
Literal Writer view boxes and imported width/height guides qualify.
[Shape anchoring and wrapping](#pictures)

Groups retain nesting, order, geometry, names, descriptions and pictures. Labels keep styled
text, links and whitespace. Solid fill and stroke, opacity, width, supported shadows, insets
and `lr-tb` orientation stay editable. Other writing modes, child anchors, drawing overrides,
collapsed/empty groups, group effects, transforms and unlisted contours need permission.

Grouped connectors use sibling rectangle side midpoints. Routes are straight, up to five
orthogonal segments or one to four open cubics within 0.02 mm per axis of a preset. Explicit
sides allow two twips of rounding per axis. Inferred sides need a unique match within 0.01 mm.
Word reroutes on edit. Writer can lose attachments. Lossy output keeps supported saved routes
and sites, uses lines for standalone connectors, and keeps single open paths as unattached
freeforms, including nonpreset cubics. Inline starts can follow the baseline with matching
end displacement. Two rectangle sites can fix translation at fixed paragraph offsets.
Square-wrapped paths can overhang fixed-margin single-column pages. Other routes are omitted.

Frames retain fixed width, fixed/content height, inline/floating placement, solid fill, uniform
borders and padding. Fixed frames can join groups. Stories keep supported paragraphs, lists,
tables, links and inline pictures.

| Feature | Mapping and limits |
| --- | --- |
| Direct pictures | With permission, fixed run-through frames with known insets keep edge, content or margin offsets. Uniform borders supply width. Side pictures share a resizable group and stacking. Explicit paragraph offsets preserve layering on movement. Other floating pictures become inline, in separate paragraphs when standalone. |
| Width and bounds | Unbounded nonwrapping frames use available single-column width and fonts. Fixed width wraps. Variable bounds, tables/manual breaks in auto width and `FrameAutowidthWithMorePara` warn. The latter uses container width for multiparagraph frames. Equal positive bounds fix size. Auto height needs room for content. Lossy output drops caps and uses positive minima as initial heights. |
| Chains | Fixed named floating frames link in the body or one header/footer. Continuations may use an empty paragraph. Unmapped chains stay separate, repeated links use the first expanded copy, and nested boxes need permission. |

### Equations

Inline MathML and manifest-linked formulas become editable Word math. Matched StarMath
must agree in `func` spelling, delimiter direction and operand scopes. Unsupported structures
and unverified StarMath keep supported previews with permission.

| Feature | Editable subset |
| --- | --- |
| Tokens and grouping | Identifiers, numbers, fixed operators, text/rows and square/indexed roots. StarMath adds escaped quotes, decimal/scientific numbers, infinity, Greek names, unary signs and Latin trig, exponential/log keywords. Juxtaposition preserves groups and differentials. |
| Fonts and size | MathML token/`mstyle` normal/italic/bold/bold italic and native or editable sans/monospace. StarMath `bold`, `nbold`, `italic`, `nitalic` scope weight/slant. `font serif`, `font sans`, `font fixed` apply to Latin names, digits and quotes. Greek/operators use native styling. Formula settings choose faces. Liberation Serif/Sans/Mono map to Times New Roman/Arial/Courier New. MathML sizes and StarMath `size` use half-points, with explicit operand sizes or relative defaults. |
| Color | Token, rule, radical and delimiter paint, including StarMath RGBA. Independently colored delimiters become literal operators with permission. |
| Scripts and fences | One script pair per side, centered/mixed scripts and missing slots. `rsub`/`rsup` and `sub`/`sup` in either order. `mfenced` and expanded rows keep paired/one-sided fences, uniform separators including `mline`, and independently sized fixed or growing nested edges. Mixed separators use diagnosed literals. |
| Fractions and hidden math | Barred, barless and bevelled fractions, `over`, `frac`, `wideslash`, `binom`, linear `slash` and fixed reverse slash. `widebslash` uses fixed slash with permission. Custom rule thickness/alignment needs permission. `mphantom`/`phantom` keep hidden content and space. |
| Arrays | Pad short rows and keep blanks. Conflicts warn and take table alignment. StarMath stacks and `newline` use arrays (one column for uniformly left/right). Overrides, spans and labeled rows need permission. |
| Accents, operators and limits | Fixed hats/dots/tildes, stretched vectors, over/underlines and annotated over/underbraces. Stretched hats or fixed vectors need permission. Grouped sums, products and integrals preserve bounds. Side bounds use n-ary constructs. Vertical/mixed placement stays editable. `lim`, `liminf`, `limsup`, `from`, `to` preserve grouped vertical limits. |

Fixed dimensions, custom offsets, floating placement, other stretching and unmapped formatting
need permission. Unmapped object/display settings are diagnosed.

### Pages and sections

#### Page starts and grids

Page dimensions, margins, orientation, alignment and numbering survive.

| Feature | Mapping and limits |
| --- | --- |
| Masters | Layout prefers explicit default, first-block master, then Writer's last Standard. Nonempty `style:display-name` wins. Paragraph and table masters start pages on each occurrence. Cell masters are inactive. |
| Boundaries | Sections carry geometry, masters, table boundaries and page-start restarts. Later master-bound restarts use odd/even sections with parity pages, shared stories and shared margins. Ordinary breaks stay in their section. `auto` clears inherited breaks and restarts and allows both `fo:break-before` and `fo:break-after`. |
| Editable Page Before | Plain children inherit the break and `auto` reset in grid-free, single-column body flow. Matching visible unprotected sections allow one three-level chain or independent two-level chains. Shared owners and groups of three or more chains each need an active break. A later same-owner break can keep the first dormant. Incompatible descendants or stories, tables, headings, section entry, active break-after, column breaks, masters and restarts use direct breaks or sections. |
| Grids | Compatible horizontal metrics, explicit base height, zero ruby height. Snap off clears inherited and cached flags. Ordinary paragraphs inherit through at most one plain intermediate. Unindented left-aligned children can own positive margins with contextual spacing off. Word can drop parent-equal settings. Centering, ruby baselines, visible or printed rules and snap with exact, non-100% proportional or above-pitch minimum heights need permission. `MsWordCompGridMetrics=false` affects non-grid CJK too. |
| Column breaks | Qualified later paragraph breaks stay dormant unless `TreatSingleColumnBreakAsPageBreak=true`, which uses page breaks in one column and column breaks after widening. Leading, body-boundary break-after and pre-table breaks need permission. |
| Page sequences | `text:page-sequence` keeps blanks, masters, ordered page drawings and frame links. Flowing body blocks are incompatible. Unsupported anchors and drawings need permission. |

#### Margins, gutters and borders

Even pages mirror margins and gutters. Diagnosed fallbacks use the first mixed policy,
fold mirrored top gutters into the margin and reset negative margins. Separate gutters
preserve body area and columns. `style:margin-gutter` and `loext:margin-gutter` inherit or reset at zero.
`GutterAtTop` overrides binding. Top gutters default to zero. Nonnegative gutters must fit
the binding margin. Geometry uses the 22-inch and twip limits. Unsupported flow needs permission.

Page insets include strokes and padding. Word uses one text or page origin. Incompatible offsets
and unequal mirrored horizontal insets retain body insets with permission. Black lower-right
shadows need equal offsets within half a twip of strokes. Other shadows need permission.
A single omitted unblurred shadow retains its inset. [Stroke palette](#character-and-paragraph-formatting)

#### Columns, sections and protection

Sections become linked bookmarks. Columns use equal widths and gaps or positive weights
with adjacent indents. Unstyled nested sections use one column and restore enclosing columns.
Boundaries use paragraphs or one-twip carriers after tables. Final columns can restore directly.
OOXML allows 32,767 columns and Word 45. Fixed unequal widths can respond differently to
margin and gutter edits.
[Word's explicit count requirement](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/ef7027d4-e05d-473b-8777-dcc2aee91935).

With permission, centered black rules separate occupied columns. Asymmetry can change width,
pattern, position and extent. Disabled/zero separators stay off. Column breaks override changes.

Password-free protection keeps body defaults, nested exceptions and adjacent/terminal locks
in supported text, lists, tables and columns. Word can split nested locks. Keys, empty ranges
and protection in cells, secondary stories or history need permission.

Different automatic masters, side-only pages, outer indents, unbalanced columns,
conditional/hidden/linked sections, cell page/column changes and incompatible boundaries need
permission. Lossy output keeps editable caches and leaves links unopened. Invalid references
and unrepresentable geometry fail.

#### Page backgrounds

Opaque full-page fills become editable page color. Master automatic drawing-page paint
overrides local paint with a warning. Transparency, none, zero opacity or empty images
without local fill clear the page. LibreOffice inputs or `PrintPageBackground` can use default
paragraph shading. With paint, `PrintPageBackground` uses Word's preference with permission.
With permission, a sole translucent full-page solid drawing fill blends against white. Other
translucency becomes solid. Mixed colors, border-clipped fills, unqualified links and nonempty images
need permission.

### Headers and footers

Ordinary, left and first stories retain paragraphs, lists, tables, links, images, headings,
navigation, part-local styles and counters. Missing variants use the ordinary story. Absent or
disabled stories clear inheritance, with disabled content in unused parts. Masters govern first
pages and require matching stories at transitions. Continuous column sections inherit stories.

Margins, borderless tables and one-twip carriers keep fixed/minimum heights, gaps, indents and
dynamic spacing. Auto-height Writer stories without a body gap can use Header/Footer center/right
stops, with direct tabs on competing children. Nonzero outer margins, borders, background,
padding, page/column controls, notes and variable updates need permission.

### Footnotes and endnotes

Body notes keep live references, cross-story links, separate parts and custom
marks. Repeats keep distinct IDs and bodies. Decimal footnotes start at one at
the page bottom and can restart per page. Lower-Roman endnotes start at one
at the end. LibreOffice `meta:generator` uses zero-based offsets. Other
generators declare the first number. Custom marks leave counters unchanged.

Word uses continuous endnote flow. `ContinuousEndnotes=false` for active notes
and dormant nondefault Roman/decimal settings require permission. Writer can
drop dormant settings before first insertion.

`text:citation-body-style-name` styles references and `text:citation-style-name`
styles marks. Qualified `text:default-style-name` selects Footnote Text or
Endnote Text for new paragraphs. Existing Writer styles stay distinct.
Conflicts use native insertion.

| Editable note style | Requirements and limits |
| --- | --- |
| Contextual successors | With permission, a noncontextual creation style can lead to positive paired margins in a repeating contextual style. A repeating terminal style can use zero top and positive bottom when creation bottom is zero. Word follows named edits. Writer can retain saved spacing and copy terminal margins on Return. Citation size and pagination can differ. |
| Script formatting | Creation or ordinary repeating successors can inherit script faces, locales, sizes and color when Latin/East Asian sizes match. A complete local East Asian locale, East Asian/complex face or absolute complex size stays independent. Word can carry the typed locale forward and use shared size for Arabic. |
| Line height | Height-only named styles keep exact/minimum height in unnumbered continuations, directly or through one plain named intermediate. Positive top and zero bottom margins can be local with contextual spacing off, through one intermediate for minimum height. First numbered paragraphs stay direct. [Height with tabs](#tabs) |
| Numbering gap and columns | `NoGapAfterNoteNumber=true` keeps native spacing. Lossy omission of an automatic gap keeps text, indent and whitespace. `FootnoteInColumnToPageEnd` needs mode 15, one note column per section and single-column pages with multicolumn sections. Multicolumn pages, positive hyphenation zones, external leading off and page-start spacing on need permission. |
| Scope and pictures | Section/chapter options, masters, affixes, synchronized letters, continuation notices, nested notes and header/footer notes need permission. Inline pictures survive. Floating pictures can become inline with permission. Fixed unlabeled opaque inline-baseline rectangles without stroke, shadow or transform retain size and paint as SVG. Other drawings and frames keep ordinary label text with permission. |
| Separators | Complete solid/disabled rules keep RGB, thickness, alignment, spacing and 0–100% body-relative widths in 0.1% steps. The initial layout supplies ordinary and continued rules, including new notes. Conflicting layouts, patterns, incomplete declarations and unsupported percentages need permission. Only a zero maximum note area qualifies, meaning unbounded. |

## Comments

Body comments can cross paragraphs and tables, with distinct IDs and bodies per repeat.
Paragraphs and lists keep formatted spans, links, bookmarks, fields and pictures. Threads
need plain bodies and top-level paragraph or qualified cell anchors.

| Form | Supported anchors |
| --- | --- |
| Standalone | A resolved comment needs one unique anchor. Absent/false resolution stays open. |
| Same point or enclosing reply | Named root, up to three immediate unnamed replies at one point, all open or all resolved. One reply can enclose the named root's plain range. |
| Shared edge | One open named root and reply share an edge. Direct text extends the longer range. |
| Separate replies | Up to eight open named replies inside one open named root, or two named replies with exactly one resolved in mode 15. Direct text separates replies and fills root-only edges. |
| Shared range | Two to eight replies. Root starts first or last, ends follow start order or reverse. Two replies allow up to two direct text-only spans or one direct tab between plain text. Larger threads use plain text. |
| Table cell | Direct paragraph of an unmerged, unrepeated top-level body cell. Up to three same-point replies, first optionally named. Up to three shared-range replies use the order above and up to two text-only spans. Two replies allow two tabs. Three allow one tab or an all-open manual break. Text surrounds controls and separates tabs. With loss permission, an open root can contain up to three open replies separated by nonblank plain text at both edges and between replies. Writer keeps the thread and independent ranges. Word opens the replies as separate comments. |

Replies name the root and match its resolution except in mixed two-reply and plain four-reply
profiles. Resolved body threads need table-free layout, ordinarily mode 15 with justified
shrinking. Mixed four-reply ranges also allow mode 14 without leading, shrinking, lists,
regions, page sequences or page-wide notes. Drawings, positive hyphenation zones, deferred
list tabs, page-start spacing and unlisted thread profiles need permission.

Authors and initials allow 255 and nine UTF-16 units. Missing authors are empty. Dates require
positive four-digit years. Hour 24 rolls to midnight with its fraction and offset. Invalid values
fail. Range names are unique per story, and points may share names. Unmatched ends are ignored,
extra ends warn and repeated starts can become points. Secondary-story anchors, unmapped
blocks, box geometry, initially open boxes and date captions need permission.

Historical Writer helpers in ordinary inline body deletions need no live annotation or reference.

| Deleted anchor | Supported profiles |
| --- | --- |
| Contained | One strictly interior point/range or two text-separated points. A range at an obsolete Writer bookmark can have one separate point on either side. |
| Crossing | A once-used deletion can hold a Writer start with its end in the same live paragraph. Two ranges can share one start with distinct ends. Two deletions can each hold a start if the first range ends before the second deletion. One crossing range can coexist with one or two separated interior points. |
| Crossing with spans | A helper can sit between two direct text-only spans. Starts can be direct or annotation-only spans, with surviving text in a separate span before the direct end. Other boundaries or mixed content need permission. |
| Styled deletion | A point needs permission. Word keeps one review action. Writer can split it and leave some text and the point pending after acceptance. An interior range in a once-used deletion can span up to four named text-only spans, including a start-only span. Its helper must be unused and recording needs permission. Writer can recreate a point and split the deletion after removal and reopening. |

Acceptance drops contained comments and retains crossing ranges. Rejection restores contained anchors and crossing starts by name.

## Tracked changes

Body and note insertions and paragraph deletions stay editable. Changed marks retain joins and
breaks, including in repeated cells. Deletions keep supported spans, links, fields and
PNG/JPEG/SVG. Authors are required. Editors can add a caret paragraph to empty stories.
[Author and date limits](#comments)

### Stacked changes

Rejecting a once-used inline deletion restores content for separate review of an earlier insertion.

| Location | Content retained |
| --- | --- |
| Body or surviving note | Plain text, complete bookmark ranges, named spans, direct web and live bookmark links. A range can wrap one or two named spans. Mixed spans require nonblank text. One named note span can include word spaces or one inner manual break. |
| Ordinary paragraph in an unmerged, unrepeated top-level body cell | Mixed nonblank plain text and named spans. Tabs, manual breaks and explicit spaces can separate plain text segments when the deletion also has named spans. One tab or explicit space run may precede or follow a manual break. Inside a named span, tabs, breaks and explicit spaces need nonblank text on both sides. For mixed text or a qualified break or space, opaque color follows its parentless named style independently of direct paint. |

With permission, a hyperlink containing only three revision markers retains the deleted link
and both attributions when destinations and styles match. Plain text, spaces and sibling named
spans survive. A direct historical tab or break can sit between live named spans at an interior
deletion point. Word can split insertion review. Writer can extend links on acceptance, truncate
destinations or flatten restored note styles.

Formatting retains an earlier insertion with a resolved prior style. A once-used deletion keeps
one styled fragment between adjacent reviews with matching prior style, author and date.
Rejection in Writer restores it with review pending. Missing styles fail. Character formatting
can create separate run and mark revisions. Other attachments need permission.

### Structure and stories

| Change | Editable scope |
| --- | --- |
| Paragraphs | One leading, once-used deletion across two plain body paragraphs. First and empty join use survivor style. Second may differ in named alignment, left indent and spacing before, or only in positive trailing indent when survivor's is zero. Three paragraphs can keep two independent interiors. Longer deletions keep first and join style, with only positive named side indents where the survivor is zero (LTR for leading). |
| Moves | One plain body paragraph crosses a neighbor. Source point and complete destination share identity, text and attribution. Both use Default or Writer Standard and at most 512 printable ASCII characters with single spaces and an empty same-style join. An upward move can keep a separate insertion after surviving text. Other moves need permission. |
| Rows | Unmerged, unrepeated nonheader body rows, shared attribution and `loext:text-changes-only=false`. Deletion needs one plain deleted paragraph per cell. Insertion needs terminal U+200D in the first cell and at most one plain insertion per other cell. Other cases retain supported text history with permission. |
| Numbered items | Plain middle top-level decimal item with period, same-style item and empty join, change at next plain item. Rejection restores contiguous plain same-style counters until restart/end, optionally through one explicit backward continuation to a matching root list. Qualified historical restarts keep separate review. Other restarts keep surrounding counters. Nested lists, overlaps, unresolved continuations and incompatible changes need permission. |
| Page stories | Ordinary visible default, first and even headers/footers retain local changes and marks. See [recording policy](#recording-and-fallback). |

### Anchors in deletions

Inline body deletions keep static string getters in plain text or direct named spans.
Once-used deletions keep contained bookmark points and ranges, including overlaps and nesting.
Word can show empty pending ranges or retain accepted boundary points. Dangling references,
crossings and other variable bindings need permission.

| Bookmarks in surviving notes | Editable scope |
| --- | --- |
| Text and spans | Plain text and adjacent/separated named text-only spans. Repeated styles follow the same edits. A sole edge range can wrap plain text around one named span if nonblank plain deleted text remains beyond the opposite edge. |
| Disjoint outer ranges | Nonblank plain deleted text between ranges and beyond at least one edge. Each can enclose one strictly nested range with nonblank plain margins at both edges. |
| One outer range | Separated leaves, branches, or both, including inside a branch. A single-child chain must lead to separated siblings. Enclosing ranges need nonblank plain margins and separators. |
| Paint and geometry | Named color and opacity, including transparent or unspecified opacity. Plain named descendants can inherit paragraph paint. A style and named parent can share or split side and fixed first-line indents independently of paint. Direct run paint wins. |

Acceptance removes bookmark ranges. Rejection restores them. With permission, an outer range whose
children are all leaves can contain up to two touching pairs, including three adjacent leaves.
At a shared boundary, Writer puts inserted text in the outer bookmark only. Word also puts it
in the following bookmark.

With permission, once-used inline body deletions keep notes in plain text or direct named spans,
including one span around an anchor with its own reference style. Reference, body and text share one
review.

| Restored note feature | Behavior |
| --- | --- |
| Lists and tables | Named lists, unnumbered continuations, restarts and nine inherited levels. Word restores direct rows and unmerged text cells. Writer can drop tables. |
| Text and fields | Two named-span levels, spaces, tabs, breaks, direct HTTP(S)/bookmark links, body bookmark text references and document-wide getters. Word keeps direct surviving-note citations live. Writer can keep only caches. Direct decimal page counts update with pagination. Word can save a provisional count. Unresolved/formula values use caches. |
| Pictures | Inline PNG/JPEG/SVG retain editable dimensions and note-local links, with a following raster alternative for SVG. |
| Marks | One to ten UTF-16 units without whitespace/controls. Word can count pending automatic notes. Writer can lose ODT custom marks on reopen or store separate DOCX text. Ambiguous placeholders use caches with permission. |

Plain deletions can keep one interior point comment and one static string getter in either order.
Word can retain the cache after a variable edit and rejection. Writer can split the review.

### Recording and fallback

`text:track-changes` defaults to true and markup to visible. An empty `RedlineProtectionKey`
leaves tracking unlocked. A nonempty key retains unlocked recording with permission.
[`ShowRedlineChanges`](#editing-view-and-saved-state)

Word records document-wide. Conflicting page-story settings preserve mapped history with
permission. Unsupported secondary-story declarations, changes crossing repeats, overlapping,
empty or unattached changes, and unqualified formatting or histories also need permission.
Ranges must balance within a story. Undeclared marks are ignored. [Supported comment profiles](#comments)

## Fields, properties and indexes

### Fields

Fixed fields lock. Other fields request recalculation. Invalid flags, types or character-only
markup fail. Manual `FieldAutoUpdate` retains eligible body caches for bookmarks, simple variables,
sequences and references. Automatic editing refresh, secondary stories and manual refresh with
live pagination or metadata need permission.

| Source | Mapping and limits |
| --- | --- |
| Pages | `PAGE`, `NUMPAGES` and numbering switches. Adjacent/adjusted pages use diagnosed caches. Page and reference fields work in body and secondary stories, spans, links, lists, cells and notes. |
| Bookmark and note references | `REF`, `PAGEREF`, `NOTEREF` bind text, citation, page or direction, including forward references. Repeated IDs warn and use the first. Missing targets and unsupported formats use diagnosed caches. |
| Date and time | `DATE` and `TIME` keep typed values separate from caches. Scoped Gregorian pictures retain color, language, two/four-digit years, numeric/named months, days/weekdays, hours, minutes, seconds and AM/PM. Adjustments, non-Gregorian calendars, elapsed/fractional seconds, automatic ordering, conditional styles and apostrophes use caches. |
| Metadata | Built-ins or `DOCPROPERTY` retain fixed/live state and caches even without `meta.xml`. [Document properties](properties.md) |
| String variables | Body literal `SET` binds display and getter `REF` through edits. Static user strings use `docVars` with cross-story `DOCVARIABLE` getters. Hidden setters and case-safe aliases bind. |
| Sequence | `SEQ` supports ODF/OpenOffice increments, repeats and nonnegative Arabic/Roman/Latin resets. Bookmarks, `REF` and `PAGEREF` bind named value, page and direction. |

Updates in omitted structures or outside the body invalidate definitions. Missing or duplicate
declarations and type conflicts fail. Cached values cover computed, numeric or temporal variables,
chapter sequences and projections, caption projections, interactive inputs and simple getters
before assignment or outside the body.

### Tables of contents

- **Selection.** Document-wide TOCs select headings, styles or both, including automatic
  and contextual style variants. Heading bounds and links survive. Mixed selection
  needs matching native levels within depth. Outline level wins when a heading is selected
  twice. Disabled selectors are inactive. Word uses its list separator in the 255-character argument.
- **Templates.** Retain links, dotted right-edge numbers and one contiguous number-free range.
  Compatible outlines allow decimal chapter numbers plus space. Generated styles inherit
  formatting and tabs. Regenerating numbers with custom stops needs one dotted right tab
  in the first saved entry. Unsaved Contents styles derive from Writer Index in 5 mm steps.
  Unsaved Index Link is a plain link. Declared styles retain formatting.
- **Saved content.** Titles sit outside clean unlocked fields. Text, styles, tabs,
  links, nested fields and stale entries stay editable. Nested fields start clean and
  empty caches use one-twip carriers. Indexes follow section protection.
- **Loss policy.** Unknown templates/types, style classes, ambiguous names, Normal, unstyled
  paragraphs, secondary-story styles, marks, chapter scope, margin-relative tabs, conflicting
  styles and levels beyond depth/nine need permission. So do nested/secondary-story/cell indexes,
  non-paragraph caches and nonempty creation titles. Unsupported generators can keep caches
  as ordinary content.

## Loss policy and working set

**With `AllowLossy`, unknown elements can lose their entire subtree, including cached text.**
Recognized author, sender, file, template, sheet, chapter, page-continuation and database fields
keep valid literal caches and formatting with a warning. Fixed flags and character-only content
must be valid. Other embedded objects, live user-context/database fields and general computed
dataflow remain unsupported.

See [failure outcomes](memory.md#streams-and-outcomes), [working sets](memory.md#what-the-library-admits),
[delivery checks](qualification.md) and [reference evidence](conversion-baseline.md#report-separate-evidence-levels).
