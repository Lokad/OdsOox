# Text-document conversion: ODT → DOCX

Use `TextDocumentConverter.ConvertAsync` for ODT. “Needs permission” requires `AllowLossy`.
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
| `InBrowseMode`, `ShowRedlineChanges`, `LoadReadonly` | Web/print view, markup visibility independent of recording/comments, read-only recommendation. |
| `ProtectForm`, `ProtectBookmarks`, `ProtectFields` | Protect forms and selected sections. Disabling protected sections or enabling separate bookmark/field protection needs permission. |
| `EmbedFonts`, `EmbedSystemFonts` | Independent preferences. `EmbedOnlyUsedFonts` must be false and `EmbedLatinScriptFonts`, `EmbedAsianScriptFonts` and `EmbedComplexScriptFonts` true. See [fonts](#text-styles-and-navigation). |
| `RsidRoot`, `Rsid`, view area | Root/session IDs and four signed 64-bit zeros. Zero IDs, sessions before the root, Writer run/paragraph markers and nonzero or incomplete rectangles need permission. |
| Labels and master documents | Ordinary editing with `IsLabelDocument=false` and inactive `SaveGlobalDocumentLinks`. Synchronized labels and enabled `text:global` need permission. Master packages fail. |
| Database | Empty names and commands, command type zero. `EmptyDbFieldHidesPara` needs display fields. Lossy output keeps caches and paragraphs. |

See [editor identity and save versions](properties.md#editor-save-settings).

### Typography, paragraphs and tables

| Setting | Mapping and limits |
| --- | --- |
| `AddExternalLeading`, `UnxForceZeroExtLeading` | `noLeading` inverts the first. Forced zero with active leading needs permission. |
| `MsWordUlTrailSpace`, `MsWordCompTrailingBlanks` | Underline and align trailing spaces. The second needs permission when false. |
| `DoNotJustifyLinesWithManualBreak`, `JustifyLinesWithShrinking` | Manual-break suppression or mode 15 shrinking. Conflicts preserve alignment with permission. |
| `UseVariableWidthNBSP`, `IsKernAsianPunctuation`, `CharacterCompressionType`, `BalanceSpacesAndIdeographicSpaces` | Variable NBSP needs permission. Punctuation kerning needs run kerning. Compression 0–2 selects none, punctuation, or punctuation plus kana. Writer ignores kerning and compression controls. Half/full-width space balancing is native. |
| `AddParaTableSpacing`, `HeaderSpacingBelowLastPara` | Sum adjacent margins or use the larger. The second adds leading above 100% to the final non-table header/footer after-margin or clears it. Unresolved leading needs permission. |
| `AddParaTableSpacingAtStart`, `AddParaSpacingToTableCells`, `AddParaLineSpacingToTableCells` | True at supported page, column and story starts or cell bottoms. False needs permission. |
| `UseFormerLineSpacing`, `PropLineSpacingShrinksFirstLine` | False/true uses native proportions. |
| `IgnoreTabsAndBlanksForLineCalculation` | Inactive on uniform Latin lines or without affected whitespace. Objects and opaque content need permission. |
| `IgnoreHiddenCharsForLineCalculation` | True for ordinary mixed lines. Either value when hidden metrics fit visible or blank lines. Other metrics and fully hidden paragraphs need permission. |
| `TabsRelativeToIndent`, `AlignTabStopPosition` | Legacy origin if no ODF default. Center/right tabs need the second flag true. False needs permission. |
| `IgnoreFirstLineIndentInNumbering` | True ignores numbered first-line offsets. Defaults to true in Writer when both flags are absent (`ConsiderTextWrapOnObjPos` is the other). |
| `ApplyParagraphMarkFormatToNumbering`, `DoNotResetParaAttrsForNumFont` | True/false let marks format labels. Conflicts with the first off or inherited decorations need permission. |
| `ListLabelAlignmentIgnoresDirection` | False mirrors alignment. True or recognized older omissions keep physical alignment. Mixed directions need permission for relative alignment. |
| `MinRowHeightInclBorder`, `AdjustTableLineHeightsToGridHeight` | The first is inactive on automatic rows. False needs permission if cell padding or borders affect a fixed/minimum height. True needs permission for incompatible adjacent borders. The second snaps heights to grid. |
| `CollapseEmptyCellPara`, `TableRowKeep` | `CollapseEmptyCellPara=true` collapses trailing empties after nested content. `TableRowKeep=true` uses first-cell paragraph Keep With Next for qualified body row keeps. False collapse, first-cell Keep With Next with row keeps off, and unqualified row keeps in nested tables, cell sections or secondary stories need permission. Paragraph keeps survive. |
| `InvertBorderSpacing`, `DropCapPunctuation` | False/absent adds side borders, padding and shadows to paragraph indents. True keeps authored indents. Active drop-cap punctuation needs permission. |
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
| `UseFormerObjectPositioning` | Legacy floating origins shift, mode 15 retains origin and false uses modern spacing. Offset conflicts, negative mode 15 offsets, conflicts at wrapped neighbors and legacy offsets from paragraph tops/middles need permission. |
| `ConsiderTextWrapOnObjPos`, `ForceTopAlignmentInCellWithFloatingAnchor` | Inactive inline or with unbounded wrap-through. With influence, mode 14 retains confined alignment in body cells with square wrap, or wrap-through with the force flag. Influence off or wrap-through gives top-level tables flow-constrained placement. Overlaps and incompatible modes need permission. Cell alignment survives. |
| `UseFormerTextWrapping` | Legacy floating wrapping needs permission for [native wrap](#pictures). |
| `MsWordCompMinLineHeightByFly`, `ClipAsCharacterAnchoredWriterFlyFrames`, `ClippedPictures` | Native inline height, clipped frame widths, possible floating animations and placeholders need permission. Element anchors win. Still images and inline pictures keep dimensions. |
| `DoNotCaptureDrawObjsOnPage`, `DisableOffPagePositioning` | Inline and page anchors are never captured. With no capture flag, wrap influence enables capture, as does a LibreOffice file without configuration. The second flag keeps free wrap-through body offsets. Capture after edits, constrained page positions, unconstrained character origins, other stories and unbounded mode 15 cell anchors need permission. |
| `BackgroundParaOverDrawings`, `SubtractFlysAnchoredAtFlys`, `PaintHellOverHeaderFooter` | True shading uses Word paint order. False/absent over behind-text drawings needs permission. So do floating clipping, frames outside inline body text, and behind-text drawings with populated active headers/footers. |
| `MathBaselineAlignment` | Inactive without formulas. With permission, [equations](#equations) use Word alignment. |

## Text, styles and navigation

### Inline text and annotations

XML whitespace collapses. Explicit spaces, tabs and breaks stay significant. Paragraph order,
empties, Unicode and nested spans survive. Mark styles apply separately, subject to list-level
formatting. Numbered mark positions, unmatched bullet weight/slant and struck automatic list
tabs need permission.

| Feature | Mapping and limits |
| --- | --- |
| Ruby | Styled guide above the base. With permission, below-base moves above, one Han character may retain right-side Bopomofo with different spacing, and tabs alongside characters can shift the guide. Characterless tabbed bases and unsupported links, fields, breaks or nested ruby lose it. |
| Two-line text and kumimoji | Mode 14+ takes matching `()`, `[]`, `<>`, `{}` or no brackets. Other brackets need permission. Unbound East Asian faces use Latin. Word reduces unbroken Latin to one line. Kumimoji allows up to five leading Han, kana, Bopomofo or fullwidth Latin letters/digits at one size. Other glyphs, markup, tracking or placement use ordinary text with permission. |
| Visibility and case | Visible, hidden and `condition` with `text:condition="none"` retain independent resets. Normal/small caps and uppercase/reset retain ordinary Latin, Greek, Cyrillic, Armenian and fullwidth letters including Turkish dotted I. Sharp S, Georgian, ligatures and accented Greek in Greek runs fall outside this profile. Lowercase, capitalization, transforms with small caps and the 66% policy need permission. Word uses 80% with `SmallCapsPercentage66=false`. |
| Emphasis | Asian-only filled circles above/below, hollow circles and accents above, plus resets. Other marks and mixed-script label emphasis need permission. Writer can drop added filled circles. |
| Background and opacity | RGB/transparent paragraph and text paint is independent of cell shading. Images and drawing fills keep solid paint with permission. Writer can ignore a transparent automatic child reset over a colored parent. Word 2010 mode 14 text opacity spans 0–100% in 0.001% steps and can bind to the foreground at use. At 0%, RGB is invisible but automatic color stays opaque. Labels need bound foreground. Editors can ignore partial opacity, freeze automatic paint or reset opacity after color edits. |
| Relief, outline and shadow | Emboss, engraving, outline/reset and one RGB/resolved-foreground shadow with signed offsets and optional blur. Opacity overrides relief but keeps outlines. Otherwise relief overrides outline and shadow. Conflicts need permission. Only the first stacked shadow and supported RGB survive. Unresolved automatic foreground uses black. Relative/device offsets and system colors are omitted. Writer uses a preset shadow. |

### Styles and fonts

Named parents resolve by family, automatic styles and aliases by part. `styles.xml` font aliases
are visible in `content.xml`. Missing references, duplicates and parent cycles fail.

Word names allow 1–253 UTF-16 units without surrounding whitespace, tabs, carriage returns or
ASCII commas. A matching key or first declaration wins. Other names use generated labels with
permission. Captions keep authored names. Named paragraph styles keep parents, local vertical
margins, resets and next links. Next links allow forward references and cycles, and default to
repeating. Automatic paragraphs inherit the common parent’s link. Other explicit links need permission.

| Writer families | Editable Word profile |
| --- | --- |
| Standard, Text body | Standard can become Normal with compatible defaults and no competing name or TOC. Text body based on Standard can become Body Text for paragraphs, next links and TOCs. Zero margins allow 100% line height. Standard and its immediate bold-only automatic child can inherit Western face, absolute complex size and kerning from Normal. Standard can also inherit East Asian face. Writer may retain saved East Asian face and Latin size for Han typed within a Latin run. |
| Heading 1–9, Title, Subtitle | Native heading identities and local level, size and spacing. Applied unnumbered headings and centered titles/subtitles can inherit Western face in plain text. |
| Quotations, First Line Indent, Text Body Indent, Hanging Indent, Preformatted Text | Native parents and qualified insets, line spacing and Western type. Body Text Indent can retain saved margins in Writer. Hanging Indent follows one unled absolute left stop beyond the leading indent. |
| Caption, List, Numbering 123, Index | Native identities for Caption, List and Index. Caption follows parent face and keeps margins and line-number suppression. List and first-level decimal Numbering 123 can inherit Body Text face. |

Name conflicts, contextual spacing, competing automatic children and ambiguous order need
permission. Ordinary Writer 26.8 defaults with matching Heading/Body Text parents and an unused
unnumbered outline can expose more native styles with permission. Competing names retain their roles.

Script faces and overrides stay independent. Family and pitch hints map natively. Equal names
merge hints. Conflicts keep the first with permission. System selection and unresolved families
need permission. Matching duplicates can share warnings.

Static TrueType/CFF OpenType keep bytes, aliases and embedding/subsetting permissions for up to
four regular/bold/italic variants. Descriptors, bounds and checksums must agree. Equal files share
bindings. Conflicts warn and unused fonts stay unbound. Variable/CFF2 fonts, collections, web fonts
and unsupported descriptors or mappings are omitted. Editors can rewrite embedded fonts.

### Character and paragraph formatting

| Feature | Editable subset |
| --- | --- |
| Runs | Latin, East Asian and complex faces/aliases up to 31 UTF-16 units, including math. Sizes 1–1638 pt. Bold, italic, RGB/automatic color and resets. Superscript/subscript, percentage offsets and relative heights retain baseline resets. |
| Paragraphs | Direction, alignment, spacing, indents, autospace, keeps, paired widow/orphan counts and tabs. Lengths accept pt, in, cm, mm and pc, rounded to half-points or twips. |
| Underline | RGB or font color. Automatic/bold single lines use solid, dot, dash, long dash, dot-dash, dot-dot-dash or wave. Single solid can skip spaces. Double uses solid or wave. Other widths fall back to automatic. Patterns and weights survive color resets. Other combinations need permission. |
| Strike | Single/double solid with automatic weight, continuous spacing and font color for runs and labels. Other patterns, colors, widths, word-only lines and replacement glyphs need permission. Text and line count survive. |
| Paragraph borders | RGB solid, dotted, dashed or double strokes and resets. Word rounds strokes to eighth-points and offsets to points. Insets over 31 pt, independent adjacent edges, different partial boxes and unbound vertical padding need permission. |
| Double borders and shadows | Explicit inner, gap and outer widths or equal/thin/thick presets on paragraphs, cells and pages. Physical components set paragraph insets. Other double widths need permission for approximate equal or generic pixel width. Single strokes ignore components. Black unblurred lower-right shadows need both offsets to match all four single strokes. Other shadows are omitted with permission. Unsupported editor widths retain their stored size with permission. |

### Text flow

#### Indents and numbering

`style:auto-text-indent` uses one character for Japanese/Korean and two for other supported
languages. Resets restore inherited or explicit lengths. Font-relative mode requires no Writer
configuration or `AutoFirstLineIndentDisregardLineSpace=true`. Line-spacing mode, independent run
formatting, opaque or numbered starts and drawing labels need permission.

Left decimal line numbers keep intervals 1–100 (default 5), positive offsets to 22 inches,
continuous/per-page counts and a named character style. `text:number-lines` inherits/resets
inclusion. Word treats zero offset as automatic. Lossy output rounds zero to one twip and
disables numbering for missing offsets. Local `text:line-number` restarts in enabled groups,
disabled configurations, other formats/margins, omitted empties, counted text boxes, separators
and role collisions need permission.

Qualified single sections retain dormant interval and offset. Clear Normal's suppression to
resume. Caption and Index stay excluded. With a positive offset and empty named Line style,
or when resuming an implicit dormant style, Writer uses default Western face, absolute size
and color. Other disabled cases resume with native defaults. Pagination and empty-paragraph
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

Custom sets replace inherited stops, including empty resets. Up to 64 records with clears fit
within ±22 inches. The default origin is the leading indent. Paragraph defaults can set
outer-margin origin or a global interval. ODF 1.4 origin overrides the legacy flag with a
warning. A zero default graphic interval uses the global interval.

| Editable profile | Scope |
| --- | --- |
| Body | Unindented LTR supports unled or dot-led left/center/right tabs through plain named styles. Outer-margin origin adds hyphen, underscore and middle-dot leaders. Indented body tabs need a positive leading indent on a non-root owner or immediate parent. Complete profiles keep trailing and first-line indents live. Nonnegative overrides need three positive inherited indents. Hanging, incomplete overrides and replacements stay direct. |
| Note continuations | Three positive indents, unled outer-margin left stop and optional dot-led center. Up to two plain named links, or three for existing notes with pairs. Indent owners can split if stops fit. The first stop must follow line start. Repeating successors can inherit stops and geometry on Return. |
| Note overrides | Immediate children can keep bold, italic or opaque color, all three together in plain Latin text without ancestor emphasis. Fitting pairs accept nonnegative first-line/trailing overrides. Trailing overrides need both stops in one column. Near-edge center text can shift. |
| Note height | Off-grid, fitting pairs support immediate-child exact/minimum height with positive first-line or trailing indent. Inline formatting or local height with zero indents stays direct. New-note successors can inherit minimum height with local margins, one inherited unled left tab and three positive indents. |

Decimal tabs need authored `.` and explicit `en-US`. Word uses the host separator for tabs and
`decimalSymbol` for fields. Explicit supported leader characters override the line style.
Single solid, dotted and dashed lines use native leaders.
[Host separator](https://support.microsoft.com/en-gb/word/use-decimal-tabs-to-line-up-numbers-with-decimal-points) ·
[DOCX `decimalSymbol`](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.decimalsymbol)

Other delimiters, leaders, double lines, colors, widths, placements, cell-default intervals,
positive extensions, active zero intervals and shifted grids need permission. So do `TabOverflow`
on custom stops and `TabOverMargin` or `TabOverSpacing` on all stops. Tabs, stops and interval survive.

#### Language and text metrics

| Feature | Mapping and limits |
| --- | --- |
| Punctuation | East Asian autospace, normal/strict breaks and simple/hanging punctuation inherit independently and depend on language. Writer ignores autospace and strict-break off flags and reverses the hanging flag. |
| Script selection | Latin, East Asian and complex faces and languages inherit separately. Full RFC tags win. Numbering needs complete locales. Script or country alone needs permission. Unset graphic languages inherit the containing language. |
| Size and weight | Relative size and offset resolve against the script parent or default (12 pt fallback). Half-point sizes, normal/bold at 400/700. Invalid weight fails. Word keeps separate complex size, weight and slant. Unclassified characters follow the preceding script, initially Latin. |
| Kerning and tracking | Separate inheritance and zero reset. Twip rounding within ±22 inches. Pixels need permission. Writer kerns at any nonzero threshold. |
| Baseline | Numeric offsets use unscaled script height. Default height is 58% off baseline, 100% on it. Explicit height with auto alignment rises 33% or drops 8%. Round once to half-points. Outside ±22 inches or 1–1638 pt fails. Relative placement needs bound styles and compatible labels. |
| Automatic color | Local automatic-color setting outranks local RGB, which outranks inherited automatic color. False restores bound RGB or default black. |

Disabling one-word expansion needs a centered named paragraph without local final-line alignment.
Incompatible script metrics in labels/note marks, other weights, oblique, font lists,
relative automatic/default values, list-level relative sizes and relative sizing with nonzero
offsets need permission. The first face or supported size survives. Defaults are Liberation Serif
12 pt, black, ordinary text and zero paragraph spacing.
[ODF script classification](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-style_script-type)

#### Direction and paragraph spacing

LTR/RTL inherit and reset (`page` selects LTR). Logical alignment follows direction. Physical
edges stay fixed. Vertical, sideways or automatic direction and RTL objects need permission.
Named body inheritance generally needs a master-style group without a competing default.

| Editable paragraph properties | Named style profile |
| --- | --- |
| Alignment | Center and physical right in unindented LTR, or explicit LTR with positive sides when the first line stays at/after the body edge. Spaced center needs unoverridden alignment and spaced right needs a named left reset. Justify and a left reset need plain unindented LTR children. Logical start/end work on unindented LTR/RTL chains with explicit direction on automatic terminals. |
| Keeps and indents | One or two adjacent owners can supply Keep With Next and Keep Together through plain chains. Keep Together needs fixed height and widow control off. Both flags and positive ancestor leading permit local signed sides, fixed first-line/hanging indents and nonnegative contextual margins. Hanging stays within positive leading. Negative leading needs a positive fixed offset or reset. Local heights require no competing leading. |
| Split indent, size and height owners | Plain body descendants can keep positive leading, signed trailing and fixed first-line geometry in separate owners. A Keep Together child may retain its own height while an ancestor controls size and paired widow/orphan counts of zero or two. Minimum/above-single height with the immediate parent needs nonzero trailing indent. A child can own distinct fixed height and a hanging offset within leading indent owned by the intermediate when no paragraph style derives from the child. Contextual hanging, minimum and proportional profiles can use authored styles directly. |
| Automatic first line | Plain text and face-only spans inherit Western size. Font-relative Latin indents follow a size-owning root through up to two named descendants. A named descendant can turn auto off and keep fixed/hanging geometry. DOCX keeps character units and direct run size. Writer reopens with its automatic switch off. |
| Margins and spacing | Named body/cell styles and plain descendants keep editable indents. Automatic children can preserve named owners with limited local margins. Distinct paired positive margins must each differ from the named value. One distinct positive margin needs an opposite zero. Nonnegative paired margins, fixed first line and contextual spacing can share a named style across compatible siblings. A named contextual leaf with signed trailing and hanging indents can keep its own style beside an inherited fixed height. Competing resets and next links can need separate styles. |

Top, middle and baseline character alignment inherit. Bottom and explicit auto need permission.
Paired widow/orphan twos enable control, paired zeros or ones disable it, and other pairs keep
inherited control with permission. Contextual spacing suppresses adjoining margins within a style
or named parent. Local margins, resets and run/mark formats take precedence. Conditional styles
are unsupported. See [cell indents](#tables).

| Editable line height | Scope |
| --- | --- |
| Body | Fixed, 50–100% and above-single in named or top-margin-only automatic styles. Automatic paired margins can keep fixed and above-single height with contextual spacing off. Fixed heights also pass through plain master-group descendants. |
| Cells | Fixed width, one section and no grid. Named, plain or immediate child with positive top, zero bottom and contextual spacing off. One intermediate may own an override/reset. Other cases stay direct, including automatic widths. |
| Minimum | Grid-free single-section body through up to two named links, and named children in active auto-height default headers/footers without a body gap. |
| Drawings | Fixed run-through needs paragraph offsets. Bottom-to-baseline inline allows paired margins with contextual spacing off, normal spacing and zero margins/offsets. Top-to-baseline needs four explicit zero margins and unraised text. |

`fo:line-height` overrides inherited minima and extra leading. Proportions round to 1/240 line
and lengths to twips. Heights outside positive native units fail with `UnsupportedInput` and
`FormatLimit`. Standalone zero line spacing resets to normal. Extra leading, pixels,
font-independent spacing and minimum plus leading need permission. Word can drop parent-equal
settings on save, including direct margins saved at equality, and can drop the direct contextual
spacing flag. Writer can clamp below 50% and make terminal spacing direct.

Word uses mark metrics for blank paragraphs and trailing empty lines. Different default fonts,
formatted breaks or whitespace and joins across incompatible properties or sections need permission.

### Links and bookmarks

| Feature | Mapping and limits |
| --- | --- |
| Links | Keep labels, formatting, whitespace, tooltips, frames and supported on-request, new and replace behavior. Relative links leaving the package rebase without opening targets. Ordinary Writer Internet Link body links use Word's Hyperlink style for opaque color and single underline. Explicit paint stays local. Tooltips over 260 characters and frames over 255 warn and are omitted. |
| Bookmarks | Points and ranges support overlaps, forward links and cross-paragraph ranges in one story. Safe unique ASCII names of up to 40 characters survive. Other names are replaced and internal links updated. External deep links need the new name. Self-links target document start. Duplicate or unbalanced IDs fail. |
| Fallback | Unmapped package/object/heading fragments, XML-ID/RDF semantics, named anchors, automatic activation and visited styles keep labels with permission. |

## Lists, headings and tables

### Lists

Nine levels retain starts, restarts, headers, multi-paragraph items, implicit ancestors and explicit
continuations. The first direct paragraph advances numbering. Named and automatic scopes retain
inheritance and local font aliases. Active levels above nine and counter overflow fail. Extra
definitions and names over 253 UTF-16 units need permission. Shortening preserves bindings,
counters, commas and character boundaries.

Decimals, repeated Latin letters (a…z, aa, bb…), Roman numerals, suppressed labels and Unicode
bullets retain modern alignment, indents, margins, tabs, separators and fonts, or legacy minimum
distance. Mixed-direction physical alignment and first-line offsets with reserved label space need
permission.

| Setting | Mapping and limits |
| --- | --- |
| `NoNumberingShowFollowBy` | Keeps empty-label separators. |
| `TabAtLeftIndentForParagraphsInList=true` | Hanging indent and list stop. Writer-skipped stops in mode 15 and tabs between inner/list stops with the flag off need permission. Authored tabs survive. |
| ODF and LibreOffice list formats | Named formats override legacy affixes and display level. Literals and reordered/repeated placeholders are supported. Declaring part wins. Suppressed counters and references above the active level contribute no number. Suppressed LibreOffice ancestors can drop surrounding literals. Missing levels warn and stay literal. Numeric bullet placeholders, literal percent-digit sequences, trailing suppressed references, conflicting names and inline bullet formats need permission. Named format or bullet wins. |

Literals can substitute for missing ancestors while the current counter stays live. Word can
drop repeated current-level placeholders and line feeds, truncate after 31 UTF-16 positions
(one per placeholder) or read references above nine literally. Affected cases and
`UnbreakableNumberings=false` need permission. Writer can wrap by default.

Affixed and supplementary-plane bullets use constant templates. Sized embedded PNG/JPEG bullets
stay editable with permission. Other images, synchronized letters (aa, ab, …), consecutive counters
across levels, item overrides, numbered paragraphs, non-100% bullet sizes and percent affixes need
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

| Feature | Supported subset |
| --- | --- |
| Grid | Up to 63 columns, rectangular merges, unmerged repeats, nesting, paragraphs and lists. Overlaps, out-of-grid merges, missing covered cells and vertical merges in repeats fail. Missing trailing cells become empty. Duplicate XML IDs warn and use the first. |
| Layout | Parent, row, column and family styles resolve before local text formatting. Names become captions. Widths, fixed weights, alignment, indents, heights, splits, contiguous leading headers, fills, padding and borders stay editable. Fixed/minimum heights inherit separately. Optimal rows grow from minima. Max height is 31,680 twips and fixed heights round to at least one. |
| Editable tabs and indents | Fitting tabs stay live in fixed-width left-aligned body cells or centered tables with multiple absolute columns that fit the body. Immediate children can keep bold, italic or opaque color. Editable indents need top-level fixed width, nonnegative left and zero right insets. One column allows left/center alignment. Multiple positive absolute columns allow center, or left/right in single-column flow. Repeats, headers, merges, explicit row heights and vertical center/bottom alignment stay direct. |
| Vertical text | With permission, direct `tb-rl` maps to editable `tbRlV` in unmerged, unrepeated, top-aligned fixed-height cells in nonheader rows without tracked row changes. The fixed-width left-aligned body table needs multiple absolute columns, zero or absent left indent and collapsed borders. Geometry can differ. Writer can resave as `tbRl`, changing Word glyph orientation. Other profiles omit direction with permission. |
| Borders | The wider exact-decimal edge owns a collapsed pair before rounding. Excess precision fails. Explicit sides override shorthand. Generic [double borders](#character-and-paragraph-formatting) use 0.25–12 pt strokes and gaps unless components are set. Word can draw competing partial borders separately. Ownerless merge segments keep source borders with permission. |

Separate borders, formulas and types, covered-cell content and styles, noncontiguous headers and
weights without total width need permission.

## Pictures, pages and stories

### Pictures

Manifest PNG, JPEG and SVG keep their bytes, including unused images. IRIs allow escapes and
dot segments. Missing or malformed parts fail. SVG validation resolves no external resources.
The first supported variant wins. A following PNG/JPEG acts as the Office 2019+ SVG fallback.

| Effect | Mapping and limits |
| --- | --- |
| Anchors and wrap | Inline, paragraph, character and page anchors keep geometry, reference areas, stacking, mirrors, metadata and whole-image links. Square, top-bottom and run-through support unlimited counts. Finite counts need permission. Standalone frames anchor to the first paragraph or one-twip carrier on page one. Later frames need explicit page sequences. Dynamic wrap keeps two-sided square wrap and `SurroundTextWrapSmall` with permission. A nonnegative dynamic threshold requires dynamic wrap. |
| Size | Missing dimensions can be inferred from raster density (or 96 dpi) and intrinsic ratio with permission. An SVG frame missing either dimension and without a raster alternative is omitted with permission. Nonpositive `ImagePreferredDPI` uses Word's insertion size. Positive values need permission and leave sizes intact. |
| Shift and opacity | Baseline plus shift within ±22 inches. Inherited 0–100% opacity multiplies alpha in 0.001% steps. |
| Raster color | Standard color, 100% gamma and no inversion. Editable watermark brightness/contrast needs permission and a direct unparented style on a fixed ungrouped paragraph-anchored body picture. Opaque 8-bit RGB PNG only, without ancillary chunks, interlace, crop, transform or conflicting effects. Other adjustments also need permission. |
| Crop | Signed physical insets to 0.001%, plus auto reset, for density-tagged PNG/JPEG without EXIF. Empty crops fail. SVG, missing density or EXIF lose cropping with permission. |
| Transform and shadow | Translation/rotation in authored order for fixed run-through pictures with page-relative offsets. Other anchors, grouping, scale or shear need permission. Shadows inherit visibility, RGB, opacity and signed offsets. Visible shadows need color and both offsets. Inline flow reserves space when both opacities are nonzero. Blur and generic style shadows need permission. |
| Contour | One closed straight-edged outline within the original floating raster bounds. Outside/full wrap keeps the side. Crop, mirrors, regeneration, curves, multiple rings and unsupported anchors lose contours with permission. `NoClippingWithWrapPolygon=true` disables paint clipping. |

External/base64 media, picture text, frame objects and conditional mirrors need permission.
EXIF orientation and color management are unsupported.

### Shapes and text frames

Word 2010+ edits square/rounded rectangles, full circles/ellipses, straight lines and enhanced
rectangles with rectangular paths, text areas and standard connection sites. Literal Writer
view boxes and imported width/height guides qualify. See [anchors and wrap](#pictures).

Groups retain nested geometry, order, metadata and pictures. Labels keep styled text, whitespace
and links. Solid paint, opacity, stroke width, supported shadows, insets and horizontal LTR
orientation stay editable. Other modes, child anchors, overrides, empty/collapsed groups, group
effects, transforms and unlisted contours need permission.

| Connectors | Requirements and fallbacks |
| --- | --- |
| Sites and routes | Sibling rectangle side midpoints. Straight, up to five orthogonal segments or one to four open cubics within 0.02 mm per axis of a preset. Explicit sides allow two twips of rounding per axis. Inferred sides need a unique match within 0.01 mm. |
| Editing | Word reroutes on edit. Writer can lose attachments. Lossy output preserves supported routes/sites, uses lines for standalone connectors, and converts single open paths, including nonpreset cubics, into unattached freeforms. Other routes are omitted. |
| Placement | Inline paths can follow the baseline. Two sites can fix translation at fixed paragraph offsets. Square-wrapped paths can overhang fixed-margin single-column pages. |

Frames keep fixed width, fixed/content height, inline/floating placement, fill, uniform borders
and padding. Fixed frames can join groups. Stories keep paragraphs, lists, tables, links and
inline pictures within those features' profiles.

| Frames | Requirements and fallbacks |
| --- | --- |
| Direct pictures | Fixed run-through frames with known insets retain edge, content or margin offsets with permission. Side pictures share a resizable group and stacking. Explicit paragraph offsets preserve layering on movement. Without qualified positioning, text-frame pictures become inline with permission, in a separate paragraph when standalone. |
| Bounds | Unbounded nonwrapping frames use single-column width and fonts. Auto height needs room for content. Fixed widths wrap. Equal positive bounds fix size. Variable bounds and tables/manual breaks in auto width warn. `FrameAutowidthWithMorePara` warns and uses container width for multiparagraph frames. Lossy output drops caps and uses positive minima as initial heights. |
| Chains | Fixed named floating frames can link in the body or one header/footer. Continuations may use an empty paragraph. Unmapped chains stay separate. Repeated links use the first copy. Nested boxes need permission. |

### Equations

Inline MathML and manifest-linked formulas become editable Word math. Matched StarMath needs
agreement on function spelling, delimiter direction and operand scopes. Unverified StarMath and
unsupported structures keep supported previews with permission.

| Feature | Editable subset |
| --- | --- |
| Tokens and grouping | Identifiers, numbers, fixed operators, text/rows, square/indexed roots and juxtaposition. StarMath adds escaped quotes, decimal/scientific numbers, infinity, Greek names, unary signs and Latin trig/log/exp keywords. |
| Fonts and size | MathML/StarMath bold and italic with scoped size in half-points. Serif, sans and fixed faces for Latin names, digits and quotes. Greek/operators use native styling. Liberation Serif/Sans/Mono map to Times New Roman/Arial/Courier New. |
| Color | Token, rule, radical and delimiter paint, including RGBA. Independent delimiter colors become literal operators with permission. |
| Scripts and fences | One script pair per side, centered/mixed scripts and missing slots. Paired/one-sided fences, uniform separators and independently sized fixed or growing nested edges. Mixed separators use diagnosed literals. |
| Fractions and phantoms | Barred, barless and bevelled fractions, linear slash, fixed reverse slash and hidden content retaining space. Wide reverse slash uses fixed slash with permission. Custom rule thickness/alignment needs permission. |
| Arrays | Padding, blanks, stacks, line breaks and table alignment. Alignment conflicts warn. Overrides, spans and labeled rows need permission. |
| Accents and bounds | Fixed hats/dots/tildes, stretched vectors, over/underlines and annotated braces. Stretched hats/fixed vectors need permission. Grouped sums, products and integrals keep side, vertical and mixed bounds. Grouped vertical limits stay editable. |

Fixed dimensions, custom offsets, floating placement, other stretching and unmapped formatting
need permission. Unmapped object/display settings are diagnosed.

### Pages and sections

#### Page starts and grids

Page dimensions, orientation, alignment, margins and numbering survive.

| Feature | Mapping and limits |
| --- | --- |
| Masters and boundaries | Explicit default, first-block master, then Writer’s last Standard. Display name wins. Paragraph/table masters start pages on every use. Cell masters are inactive. Sections carry layout changes and page restarts. Later master-bound restarts use odd/even sections with shared stories and margins. Ordinary breaks stay local. Auto clears inherited breaks and restarts and allows before/after breaks. |
| Editable Page Before | Plain children inherit breaks or auto resets in grid-free, single-column body flow. Matching visible unprotected sections allow one three-level chain or independent two-level chains. Shared owners and groups of three or more chains need an active break in each. Later same-owner breaks can keep the first dormant. Incompatible descendants or stories, tables, headings, section entry, active break-after, column breaks and master/restart changes go direct. |
| Grids | Horizontal metrics, explicit base height, zero ruby height. Snap off clears inherited/cached flags. Ordinary paragraphs inherit through at most one plain intermediate. Unindented left-aligned children can keep positive margins with contextual spacing off. Word can drop parent-equal settings. Centering, ruby baselines, visible/printed rules and snap with exact, non-100% proportional or above-pitch minimum heights need permission. `MsWordCompGridMetrics=false` also affects non-grid CJK. |
| Column breaks | Later paragraph breaks stay dormant unless `TreatSingleColumnBreakAsPageBreak=true`, which uses page breaks in one column and column breaks after widening. Leading, body-boundary break-after and pre-table breaks need permission. |
| Page sequences | Preserve blanks, masters, ordered page drawings and frame links. Flowing body blocks are incompatible. Unsupported anchors/drawings need permission. |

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

Ordinary, left and first stories retain text, lists, tables, links, images, headings, navigation,
part-local styles and counters. Missing variants use the ordinary story. Absent or disabled
stories clear inheritance. Disabled content stays in unused parts. Masters govern first pages
and need matching stories at transitions. Continuous column sections inherit stories.

Margins, borderless tables and one-twip carriers preserve fixed/minimum heights, gaps, indents
and dynamic spacing. Auto-height Writer stories without a body gap can use Header/Footer
center/right stops, with direct tabs on competing children. Nonzero outer margins, borders,
background, padding, page/column controls, notes and variable updates need permission.

### Footnotes and endnotes

Body notes retain live references, cross-story links, separate parts and custom marks.
Repeats have distinct IDs/bodies. Footnotes default to decimal at the page bottom and can
restart per page. Endnotes default to lower Roman at document end. Both start at one.
LibreOffice generators use zero-based offsets. Others declare the first number.
Custom marks leave counters unchanged.

Word uses continuous endnote flow. Active notes with `ContinuousEndnotes=false` and dormant
nondefault Roman/decimal settings need permission. Writer can drop dormant settings before
first insertion. Citation styles separately format reference and mark. Qualified note defaults
select Footnote Text or Endnote Text for new paragraphs while retaining existing Writer styles.
Conflicts use native insertion.

| Editable note feature | Requirements and limits |
| --- | --- |
| Contextual successors | With permission, a noncontextual creation style can lead to positive paired margins in a repeating contextual style. A terminal style can use zero top and positive bottom if creation bottom is zero. Word follows named edits. Writer may keep saved spacing and copy margins on Return. Citation size and pagination can differ. |
| Scripts | Creation or repeating successors can inherit script faces, locales, sizes and color when Latin/East Asian sizes match. Complete local East Asian locale, East Asian/complex face and absolute complex size remain independent. Word can carry the typed locale forward and use shared size for Arabic. |
| Line height | Unnumbered continuations retain exact/minimum height from a height-only named style, directly or through one plain named intermediate. Local positive top and zero bottom margins require contextual spacing off. With an intermediate and local margins, only minimum height qualifies. First numbered paragraphs stay direct. See [height with tabs](#tabs). |
| Gap and columns | `NoGapAfterNoteNumber=true` keeps native spacing. Omitting an automatic gap keeps text, indent and whitespace with permission. `FootnoteInColumnToPageEnd` needs mode 15, one note column per section and single-column pages with multicolumn sections. Multicolumn pages, positive hyphenation zones, external leading off and page-start spacing on need permission. |
| Scope and pictures | Section/chapter options, masters, affixes, synchronized letters, continuation notices and nested/header/footer notes need permission. Floating pictures can become inline with permission. Fixed unlabeled opaque inline-baseline rectangles without stroke, shadow or transform become SVG. Other drawings/frames can keep label text with permission. |
| Separators | Complete solid/disabled rules keep RGB, thickness, alignment, spacing and 0–100% body-relative widths in 0.1% steps. The initial layout supplies ordinary/continued rules. Conflicting layouts, patterns, incomplete rules and unsupported widths need permission. Only a zero maximum note area qualifies (unbounded). |

## Comments

Body comments cross paragraphs and tables. Repeats receive distinct IDs/bodies. Paragraph and list
bodies keep formatted spans, links, bookmarks, fields and pictures. Threads need plain bodies
and top-level paragraph or supported cell anchors.

| Thread | Anchor rules |
| --- | --- |
| Standalone | A resolved comment needs a unique anchor. Absent/false resolution means open. |
| Same point or enclosing reply | Named root and up to three immediate unnamed replies at one point, all open or all resolved. One reply can enclose the root's plain range. |
| Shared edge | One open named root and reply share an edge. Direct text extends the longer range. |
| Separate replies | Open named root with up to eight open named replies, or two named replies with exactly one resolved in mode 15. Direct text between replies and at root-only edges. |
| Shared range | Two to eight replies. Root starts first or last, ends follow start order or reverse. Two replies allow up to two direct text-only spans or one direct tab between plain text. Larger threads use plain text. |
| Cell | Direct paragraph of an unmerged, unrepeated top-level body cell. Up to three same-point replies (first optionally named) or shared-range replies with up to two text-only spans. Two replies allow two tabs. Three allow one tab or an all-open break. Text surrounds controls and separates tabs. With permission, one open root can contain up to three open replies separated by nonblank plain text at both edges and between replies. Writer keeps the thread and ranges. Word opens separate comments. |

Replies name the root and match its resolution except in mixed two-reply and plain four-reply
profiles. Resolved body threads need table-free layout, ordinarily mode 15 with justified
shrinking. Mixed four-reply ranges also allow mode 14 without leading, shrinking, lists,
regions, page sequences or page-wide notes. Drawings, positive hyphenation zones, deferred
list tabs, page-start spacing and unlisted threads need permission.

Authors and initials allow 255 and nine UTF-16 units. Missing authors are empty. Dates require
positive four-digit years. Hour 24 rolls to midnight with fraction and offset. Invalid values fail.
Range names are unique in a story, while points may share names. Unmatched ends are ignored, extras
warn and repeated starts can become points. Secondary-story anchors, unmapped blocks, box geometry,
initially open boxes and date captions need permission.

| Historical anchor in ordinary inline body deletion | Supported profiles |
| --- | --- |
| Contained | One strictly interior point/range or two text-separated points. An obsolete Writer bookmark range can have one separate point on either side. |
| Crossing | A once-used deletion can hold a Writer start with its end in the same live paragraph. Two ranges may share a start with distinct ends. Two deletions can each hold a start if the first range ends before the second deletion. One crossing may coexist with one or two separated interior points. |
| With spans | A helper between two direct text-only spans, or a direct/annotation-only start span with separate surviving text before the direct end. Other boundaries or mixed content need permission. |
| Styled deletion | A point needs permission. Word keeps one review action. Writer can split it and leave text and point pending after acceptance. An interior range in a once-used deletion can span up to four named text-only spans including a start-only span. Its helper must be unused and recording needs permission. Writer can recreate a point and split review on removal and reopen. |

Historical helpers need no live annotation or reference. Acceptance drops contained comments and
keeps crossing ranges. Rejection restores contained anchors and crossing starts by name.

## Tracked changes

Body and note insertions and paragraph deletions stay editable. Changed marks retain joins and
breaks, including in repeated cells. Deletions keep supported spans, links, fields and
PNG/JPEG/SVG. Authors are required. Editors can add a caret paragraph to empty stories.
[Author and date limits](#comments)

### Stacked changes

Rejecting a once-used inline deletion restores content for separate review of an earlier insertion.

| Location | Content retained |
| --- | --- |
| Body or surviving note | Plain text, complete bookmark ranges, named spans, direct web and live bookmark links. A range can wrap one or two named spans. Mixed spans need nonblank text. One note span can include word spaces or one inner manual break. |
| Ordinary paragraph in unmerged, unrepeated top-level body cell | Nonblank plain text with named spans. Tabs, breaks and explicit spaces can separate plain segments. One tab or space run can adjoin a break. Within a named span these controls need nonblank text on both sides. Mixed text and supported breaks or spaces retain opaque color from a parentless named style independently of direct paint. |

A hyperlink with only three revision markers keeps both attributions and the deleted link with
permission if destinations and styles match. Plain text, spaces and sibling named spans survive.
One direct historical tab or break can sit between live named spans at an interior deletion point.
Word can split insertion review. Writer can extend accepted links, truncate destinations or
flatten restored note styles.

Earlier insertion formatting needs a resolved prior style. A once-used deletion can keep one
fragment of matching prior style, author and date between adjacent reviews. Writer rejection
leaves it pending. Missing styles fail. Run and mark revisions can be separate. Other attachments
need permission.

### Structure and stories

| Change | Editable scope |
| --- | --- |
| Paragraphs | One leading, once-used deletion across two plain body paragraphs. First and empty join use survivor style. Second may differ in named alignment, left indent and spacing before, or only in positive trailing indent when survivor's is zero. Three paragraphs allow two independent interiors. Longer deletions keep first and join style, with only positive named side indents where the survivor is zero (LTR for leading). |
| Moves | One plain body paragraph crosses a neighbor. Source point and complete destination share identity, text and attribution. Both use Default or Writer Standard and at most 512 printable ASCII characters with single spaces and an empty same-style join. An upward move can keep a separate insertion after surviving text. Other moves need permission. |
| Rows | Unmerged, unrepeated nonheader body rows, shared attribution and `loext:text-changes-only=false`. Deleted rows need one plain deleted paragraph per cell. Inserted rows need terminal U+200D in the first cell and at most one plain insertion per other cell. Other cases retain supported text history with permission. |
| Numbered items | Plain middle top-level decimal item with period, same-style item and empty join, change at next plain item. Rejection restores contiguous plain same-style counters until restart/end, through at most one explicit backward continuation to a matching root list. Supported historical restarts keep separate review. Other restarts keep surrounding counters. Nested lists, overlaps, unresolved continuations and incompatible changes need permission. |
| Page stories | Visible default, first and even headers/footers retain local changes and marks. See [recording policy](#recording-and-fallback). |

### Anchors in deletions

Inline body deletions keep static string getters in plain text or direct named spans. Once-used
deletions also keep contained bookmark points and ranges, including overlaps and nesting. Word can show empty pending
ranges or retain accepted boundary points. Dangling references, crossings and other variable
bindings need permission.

| Bookmarks in surviving notes | Editable scope |
| --- | --- |
| Text and spans | Plain text and adjacent/separated named text-only spans. Repeated styles follow the same edits. A sole edge range can wrap one named span with plain text when nonblank plain text remains beyond the opposite edge. |
| Separated ranges and branches | Disjoint outer ranges need nonblank plain text between them and beyond at least one edge. Each can enclose one strictly nested range with nonblank margins at both edges. A single outer can enclose separated leaves or branches with text between siblings and at both parent edges. A single-child chain must lead to separated siblings. |
| Touching pairs | With permission, a single outer range can have up to three touching pairs when all children are leaves. Three pairs must be disjoint. With two pairs, three adjacent leaves are supported. Writer assigns shared-boundary insertions to the outer bookmark only. Word also puts them in the following bookmark. |
| Paint and geometry | Named color and opacity, including transparent/unspecified opacity, and inherited paragraph paint through plain descendants. A named style and parent can share or split side and fixed first-line indents. Direct run paint wins. |

Acceptance removes bookmark ranges and rejection restores them. Once-used inline body deletions
can keep a plain or directly styled note anchor with permission, including an anchor with its
own reference style inside one span. Reference, body and text share one review action.

| Restored note feature | Behavior |
| --- | --- |
| Lists and tables | Named lists, unnumbered continuations, restarts and nine inherited levels. Word restores direct rows and unmerged text cells. Writer can drop tables. |
| Text and fields | Two named-span levels, spaces, tabs, breaks, direct HTTP(S)/bookmark links, body bookmark text references and document-wide getters. Word keeps direct surviving-note citations live. Writer can keep only caches. Direct decimal page counts update with pagination. Word can save a provisional count. Unresolved/formula values use caches. |
| Pictures | Inline PNG/JPEG/SVG keep editable dimensions and note-local links. An SVG can have one optional following raster alternative. |
| Marks | One to ten UTF-16 units without whitespace or controls. Word can count pending automatic notes. Writer can lose custom ODT marks on reopen or store separate DOCX text. Ambiguous placeholders use caches with permission. |

Plain deletions can keep one interior point comment and one static string getter in either order.
Word can retain the cache after a variable edit and rejection. Writer can split the review.

### Recording and fallback

`text:track-changes` and markup default to on. A nonempty `RedlineProtectionKey` keeps recording
unlocked with permission. See [markup visibility](#editing-view-and-saved-state).

Recording is document-wide in Word. Conflicting page-story settings retain history with permission.
Unsupported secondary-story declarations, changes crossing repeats, overlapping/empty/unattached
changes and unqualified formatting or histories need permission. Ranges must balance within a
story. Undeclared marks are ignored. See [comments](#comments).

## Fields, properties and indexes

### Fields

Fixed fields lock. Other fields request recalculation. Invalid flags or types fail. Cached
fields that require character data reject nested elements. Manual `FieldAutoUpdate` keeps eligible body caches for bookmarks, simple variables,
sequences and references. Automatic editing refresh, secondary stories and manual refresh with
live pagination or metadata need permission.

| Source | Mapping and limits |
| --- | --- |
| Pages | `PAGE`, `NUMPAGES` and numbering switches. Adjacent/adjusted pages use diagnosed caches. Page/reference fields work in body and secondary stories, spans, links, lists, cells and notes. |
| References | `REF`, `PAGEREF`, `NOTEREF` bind text, citation, page or direction, including forward references. Repeated IDs warn and use the first. Missing targets and unsupported forms use diagnosed caches. |
| Date and time | `DATE` and `TIME` retain typed values and caches. Scoped Gregorian pictures keep color, language, two/four-digit years, numeric/named months, days/weekdays, hours, minutes, seconds and AM/PM. Adjustments, non-Gregorian calendars, elapsed/fractional seconds, automatic ordering, conditional styles and apostrophes use caches. |
| Metadata | Built-ins or `DOCPROPERTY` retain fixed/live state and caches even without `meta.xml`. See [document properties](properties.md). |
| String variables | Body literal `SET` binds display and getter `REF`. Static user strings use `docVars` and cross-story `DOCVARIABLE` getters. Hidden setters and case-safe aliases bind. |
| Sequences | `SEQ` supports ODF/OpenOffice increments, repeats and nonnegative Arabic/Roman/Latin resets. Bookmarks, `REF` and `PAGEREF` bind value, page and direction. |

Updates outside the body or in omitted structures invalidate definitions. Missing or duplicate
declarations and type conflicts fail. Cached values cover computed, numeric or temporal
variables, chapter sequences and projections, caption projections, interactive inputs and
simple getters before assignment or outside the body.

### Tables of contents

- **Selection.** Document-wide heading, style or mixed selection, including automatic and
  contextual variants. Mixed selection needs matching native levels within depth. A heading
  selected twice uses its outline level. Bounds and links survive. Word uses its list separator
  in the 255-character argument.
- **Templates.** Links, dotted right-edge numbers and one contiguous number-free range.
  Compatible outlines allow decimal chapter numbers plus space. Generated styles inherit formatting
  and tabs. To regenerate with custom stops, the first saved entry needs one dotted right tab.
  Unsaved Contents styles derive from Writer Index in 5 mm steps. Unsaved Index Link is a plain
  link. Declared styles retain formatting.
- **Cache.** Titles sit outside clean unlocked fields. Text, styles, tabs, links, clean nested fields
  and stale entries stay editable. Empty caches use one-twip carriers. Indexes follow section
  protection.
- **Fallback.** Unknown templates/types, style classes, ambiguous names, Normal, unstyled
  paragraphs, secondary-story styles, marks, chapter scope, margin-relative tabs, conflicting
  styles and levels beyond depth/nine need permission. So do nested/secondary-story/cell indexes,
  non-paragraph caches and nonempty creation titles. Unsupported generators can keep caches as
  ordinary content. Disabled selectors are inactive.

## Loss policy and working set

**With `AllowLossy`, unknown elements can lose their entire subtree, including cached text.**
Recognized author, sender, file, template, sheet, chapter, page-continuation and database fields
keep valid literal caches and formatting with a warning. Fixed flags and character-only content
must be valid. Other embedded objects, live user-context/database fields and general computed
dataflow remain unsupported.

See [failure outcomes](memory.md#streams-and-outcomes), [working sets](memory.md#what-the-library-admits),
[delivery checks](qualification.md) and [reference evidence](conversion-baseline.md#report-separate-evidence-levels).
