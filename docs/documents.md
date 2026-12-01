# Text-document conversion: ODT → DOCX

Use `TextDocumentConverter.ConvertAsync` with ODT input and DOCX output.
See the [usage example](../README.md#use-the-library) and
[stream, failure and ownership contract](memory.md).

The profile accepts ODF 1.2, 1.3 and 1.4 ZIP32 packages with matching
mimetype and manifest identities, safe XML, and validated paths and CRCs.
Encryption and ZIP64 fail. Empty script and event registries are accepted.
Script code, event bindings and unknown registry content require loss permission.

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

| Setting | DOCX behavior |
| --- | --- |
| `AddExternalLeading`, `UnxForceZeroExtLeading` | `AddExternalLeading` maps to the inverse `noLeading`. `UnxForceZeroExtLeading=true` with active external leading requires loss permission. |
| `MsWordUlTrailSpace`, `MsWordCompTrailingBlanks` | The first controls underlining of trailing spaces. The second accepts `true` for native alignment and underlining. `false` requires loss permission. |
| `DoNotJustifyLinesWithManualBreak` | Suppresses justification at manual line breaks. |
| `JustifyLinesWithShrinking` | `true` uses Word mode 15 for justified paragraphs and their styles. `false` uses legacy justification. Conflicting layout modes require loss permission and keep authored alignment. |
| `UseVariableWidthNBSP` | `true` requires loss permission. Characters retain Word's fixed-width behavior. |
| `IsKernAsianPunctuation`, `CharacterCompressionType` | Punctuation kerning requires run kerning. Compression is independent. `0` disables it, `1` compresses punctuation and `2` also compresses Japanese kana. Pinned Writer ignores both DOCX controls. |
| `BalanceSpacesAndIdeographicSpaces` | Balances half-width and full-width spaces. |
| `AddParaTableSpacing` | Adds adjoining margins when `true`. Otherwise Word takes the larger margin. |
| `HeaderSpacingBelowLastPara` | Suppresses after-spacing when false or omitted. True keeps the margin and adds proportional leading above 100%. Applies to the final paragraph of an active header or footer outside tables. Unresolved or unrepresentable leading requires loss permission. Direct overrides move with the paragraph and named style margins stay intact. |
| `AddParaTableSpacingAtStart`, `AddParaSpacingToTableCells`, `AddParaLineSpacingToTableCells` | `true` accepts native spacing at supported page, column and story starts or at the bottom of cells, respectively. `false` requires loss permission. |
| `UseFormerLineSpacing`, `PropLineSpacingShrinksFirstLine` | Accept native proportional spacing (`false` and `true`, respectively). Other values require loss permission. |
| `IgnoreTabsAndBlanksForLineCalculation` | Inactive for ordinary text with uniform Latin metrics or without affected whitespace. Authored line breaks separate the checks. Inline objects or opaque content can require loss permission. Whitespace and formatting stay editable. |
| `IgnoreHiddenCharsForLineCalculation` | `true` uses native hidden text on ordinary mixed lines. Both values work when hidden metrics fit the visible line or match a blank line. Other metrics and fully hidden paragraphs require loss permission. |
| `TabsRelativeToIndent`, `AlignTabStopPosition` | The first supplies the legacy custom tab origin when the ODF paragraph default omits it. The second accepts Word's centered and right-aligned tab layout (`true`). `false` requires loss permission. |
| `IgnoreFirstLineIndentInNumbering` | `true` ignores the first-line offset on numbered lines. Writer configuration defaults to this when it also omits `ConsiderTextWrapOnObjPos`. |
| `ApplyParagraphMarkFormatToNumbering`, `DoNotResetParaAttrsForNumFont` | The first lets paragraph marks format numbering when `true`. Otherwise conflicting mark properties require loss permission. The second accepts `false` for native label formatting. Paragraph-decoration inheritance requires loss permission. |
| `ListLabelAlignmentIgnoresDirection` | `false` mirrors alignment with direction. `true` and omission by recognized older producers keep physical alignment. Mixed directions within a level require loss permission and use one editable list with relative alignment. |
| `MinRowHeightInclBorder` | `true` uses native row sizing for supported borders. Affected fixed or minimum rows with `false` and unqualified adjacent borders require loss permission. Automatic rows ignore the flag. Heights, padding and borders remain editable. |
| `AdjustTableLineHeightsToGridHeight` | Snaps table line heights to the document grid. |
| `CollapseEmptyCellPara` | `true` accepts native collapse of an empty trailing cell paragraph after nested content. `false` requires loss permission. |
| `TableRowKeep` | `true` uses native row keeps in ordinary body tables. First-paragraph keeps in the first cell require loss permission with `false`, nested tables, cell sections or secondary stories. Paragraph keeps remain intact. |
| `InvertBorderSpacing` | False or omitted includes side borders, padding and supported shadows in paragraph indents. True keeps authored indents. Cell borders are independent. |
| `DropCapPunctuation` | Affects drop-cap sizing. Drop caps require loss permission and keep paragraph text. |
| `UseOldPrinterMetrics`, `OutlineLevelYieldsNumbering` | Accepted legacy flags ignored by Writer. |

### Printing and refresh

| Setting | DOCX behavior |
| --- | --- |
| `GutterAtTop` | Moves declared gutters to the top. Omitted widths stay zero. |
| `PrinterIndependentLayout` | `disabled` uses printer metrics. `high-resolution` uses device-independent layout. `low-resolution` retains device independence with a virtual-printer resolution warning. |
| Printer defaults | Accept empty `PrinterName`, `PrinterSetup`, `PrintFaxName`, enabled `AllowPrintJobCancel`, `PrintTables`, `PrintLeftPages`, `PrintRightPages` and disabled `PrinterPaperFromSetup`, `PrintPaperFromSetup`, `PrintReversed`, `PrintProspect`, `PrintProspectRTL`. Other values require loss permission. |
| `PrintDrawings`, `PrintGraphics` | Last declaration wins. `true` accepts native printing preferences. `false` requires loss permission and keeps editable objects. |
| `PrintAnnotationMode` | Accepts 0–3 without comments. Other values or retained comments require loss permission. Word controls markup printing. |
| `PrintHiddenText` | `false` accepts Word's default. `true` requires loss permission with hidden-text styles or fields. Supported hidden content stays editable. |
| `PrintEmptyPages` | `true` uses native printing. `false` requires loss permission with numbered page restarts that can insert blanks or with left/right-only layouts. Authored blanks remain printable. |
| `PrintBlackFonts`, `PrintControls`, `PrintTextPlaceholder` | Accept defaults (`false`, `true`, `false`). Forced black printing always requires loss permission. Opposite control or placeholder flags require it when the corresponding content occurs. Form controls and text placeholders also require loss permission. |
| `ContinuousEndnotes` | `true` uses native continuous flow. `false` requires loss permission with endnotes, which stay editable in the native flow. |
| `FieldAutoUpdate` | Manual refresh preserves caches of body text bookmark references, simple variables, sequences and sequence-value references. Automatic editing refresh, secondary stories and manual refresh mixed with live pagination or metadata fields require loss permission. Inactive without refresh-dependent fields. |
| `ChartAutoUpdate`, `LinkUpdateMode` | Chart refresh is inactive without charts. Writer charts require loss permission and keep supported previews. `LinkUpdateMode` accepts 0–3. Writer imports using its editor profile. Linked sections require loss permission and retain their caches. |

### Drawing layout

| Setting | DOCX behavior |
| --- | --- |
| Floating frames | Native anchor offsets depend on layout mode. Legacy modes shift the origin and mode 15 uses the unshifted origin. Offset mismatches, negative paragraph-relative positions for wrapped drawings in mode 15, and vertical offsets beside wrapped frames or tables require loss permission. |
| `UseFormerObjectPositioning` | `false` uses modern spacing. Legacy positioning, including omission in a Writer configuration, requires loss permission for floating drawings positioned from the top or middle of a paragraph. |
| `ConsiderTextWrapOnObjPos` | Inline and unbounded wrap-through placement are independent of the flag. In top-level body tables, flow-constrained drawings with paragraph-relative offsets use native placement when the flag is off or the drawing wraps through. Other cases follow the cell rules or require loss permission. |
| `ForceTopAlignmentInCellWithFloatingAnchor` | With wrap influence enabled, `true` uses mode 14 for paragraph-relative wrap-through drawings confined to an aligned body cell. Mode 14 also handles confined square wrapping with wrap influence. The cell alignment is preserved. Outside overlaps, incompatible combinations and mode 15 require loss permission. |
| `UseFormerTextWrapping`, `SurroundTextWrapSmall` | The former affects floating drawings with text wrap. Those require loss permission and use native wrapping. The latter affects floating dynamic wrap, which requires loss permission and uses two-sided square wrapping. `style:wrap-dynamic-threshold` takes a non-negative length on the element declaring `style:wrap="dynamic"`. |
| `MsWordCompMinLineHeightByFly` | Possible inline drawings require loss permission and use native line height. Element anchors take precedence over graphic styles. Inactive without inline drawings. |
| `ClipAsCharacterAnchoredWriterFlyFrames`, `ClippedPictures` | Enabled inline-frame clipping requires loss permission with possible inline frames. Authored widths remain. Picture clipping is inactive for supported still images and inline pictures. Possible floating animations or placeholders require loss permission. Supported pictures retain their dimensions. |
| `DoNotCaptureDrawObjsOnPage` | Inactive for inline and page anchors. Omitting it uses page capture with `ConsiderTextWrapOnObjPos` declared or in LibreOffice files without configuration. Other Writer configurations default to unbounded placement. Capture after edits, unconstrained character-relative origins, flow-constrained page positions and unbounded mode 15 cell anchors require loss permission. |
| `DisableOffPagePositioning` | `true` keeps offsets for free, wrap-through body drawings even with page capture. Other wrap modes retain their capture policy. Unqualified story anchors, flow constraints and the character-origin and mode 15 cell limits require loss permission. |
| `BackgroundParaOverDrawings` | `true` matches Word's paragraph and cell shading over behind-text drawings. False or omitted values require loss permission when both occur. Table or row fills supplied to cells also require loss permission over these drawings. |
| `SubtractFlysAnchoredAtFlys`, `PaintHellOverHeaderFooter` | Explicit frame clipping requires loss permission with floating frames or frames beyond ordinary inline body content. A body drawing behind text with a populated active header or footer also requires loss permission, regardless of the flag. Lossy conversion keeps editable content and Word paint order. |
| `MathBaselineAlignment` | Inactive without formula objects. Linked and inline equations require loss permission for this setting and use native Word alignment. |

See [editor save settings](properties.md#editor-save-settings) for format attribution and versions.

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
| Ruby | Editable above-base annotation with alignment and formatting. With loss permission, tabs at the edges or within base text and the guide remain editable in Word with different positioning. A below-base guide moves above. Other complex bases such as links, fields and nested ruby keep ordinary base content with the guide omitted. |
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

#### Indents and numbering

With `AutoFirstLineIndentDisregardLineSpace=true` or absent Writer configuration,
`style:auto-text-indent` uses editable first-line indents of one character for
Japanese or Korean and two for other supported languages. Resets restore inherited
or explicit lengths. An existing group with the flag off or omitted uses line spacing.
That mode, independently styled runs, opaque leading content, numbered starts
and drawing labels require loss permission.

Line numbering supports left decimal labels, intervals of 1–100, positive
offsets up to 22 inches, continuous or per-page restarts, and a named character
style. An omitted interval uses Writer's default of 5. Word places numbers
automatically when the stored offset is zero. An explicit offset that rounds
to zero requires loss permission and uses a one-twip offset (0.05 pt) to keep
editable labels near the text edge. When an enabled configuration omits the
offset, Writer hides the labels. This requires loss permission and the DOCX
leaves line numbering off. Paragraph inclusion inherits and resets explicitly.
`text:line-number` applies when its own group enables numbering. An explicit
disabled numbering configuration requires loss permission. Word drops its
dormant parameters on save, and enabling numbering uses native defaults.
Local restarts, other margins or formats, skipping empty lines, counting text
boxes, separators and native role collisions require loss permission. Readers
can count empty paragraphs at section changes differently. The reader handles
pagination.

#### Hyphenation

Automatic hyphenation inherits by paragraph and story. Resets and unselected
paragraphs stay disabled. Enabled paragraphs must agree on these document-wide
policies.

| Property | Supported values |
| --- | --- |
| `fo:hyphenation-ladder-count` | `no-limit` (default) or 1–65,535 consecutive lines. |
| `loext:hyphenation-no-caps` | Allow (default) or prevent hyphenation of all-capital words. |
| `loext:hyphenation-zone` | `no-limit`, omitted (both native zero), or 1–31,680 twips. Word substitutes 360 twips for zero and drops it on reexport. Positive zones require mode 12 or 14 in Word. |

Lossy conversion drops only conflicting policies. Unused styles and generated
paragraphs are inactive. Character, table and list-label policies and unmapped
limits require loss permission. Writer's default paragraph limits are accepted
while hyphenation is inactive in paragraphs and labels. Either `HyphenateURLs`
value needs loss permission with automatic paragraph hyphenation. The fallback
keeps links, text and native hyphenation. Breaks depend on reader dictionaries.

`fo:hyphenation-keep` supports `auto` and single-column `page`.
`loext:hyphenation-keep-type="column"` covers columns. The policy moves the
word, or a whole line with `loext:hyphenation-keep-line="false"`. Used
policies must agree and require Word mode 15. Lossy mode favors the layout
policy in conflicts with positive zones, disabled external leading or enabled
page-start spacing. Page-only keeping is unsupported across multiple columns
or other regions. Writer treats it as column keeping and moves the line by
default.

#### Tabs

A custom set replaces inherited stops, including with an empty set. Positions
default to the leading indent. Word permits 64 records per set counting clears,
within ±22 inches after resolution. Paragraph defaults select the outer margin
with `text:relative-tab-stop-position` and set the global interval with
`style:tab-stop-distance`. The ODF 1.4 position setting overrides a conflicting
legacy flag with a warning. Ordinary styles ignore both attributes. A cell-default
interval requires loss permission. `loext:tab-stop-distance="0"` on the default
graphic style uses the global interval for drawing labels. Other placements and
positive extension values require loss permission.

`TabOverflow` applies to custom stops. `TabOverMargin` and `TabOverSpacing` also
apply to automatic stops. Applicable settings need loss permission even when
a later edit activates a custom stop. The fallback keeps authored tabs and
stops. A zero interval with an active tab or shifted grid needs loss permission
and also keeps the stored interval.

Character alignment supports `.` with explicit `en-US`. Other delimiters need
loss permission. Word uses the host separator for tabs and `decimalSymbol` for
fields. Dot, hyphen, underscore and middle-dot leaders override line style.
Solid, dotted and dashed single lines map to native leaders. Other patterns,
double lines, separate colors and widths need loss permission.
[Host separator](https://support.microsoft.com/en-gb/word/use-decimal-tabs-to-line-up-numbers-with-decimal-points).
[DOCX `decimalSymbol`](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.decimalsymbol).

#### Language and text metrics

`text-autospace` (`none`/`ideograph-alpha`), `style:line-break`
(`normal`/`strict`) and `style:punctuation-wrap` (`simple`/`hanging`) inherit and
reset separately. Eligible punctuation depends on language. Pinned Writer
ignores off requests for autospace and line breaks and reverses hanging flags.

Latin, East Asian and complex-script language and font slots inherit independently.
Full RFC tags override legacy components. Numbering labels need complete locales,
and country or script without language needs loss permission. On Writer's
default graphic style, paired `none` language and country fall back to inheritance
with a warning when both script and full tag are absent.

Complex text with source complex formatting uses Word's distinct size, weight
and slant. The initial size is 12 pt. East Asian metrics use separate runs and
styles. Unmapped scalars follow the preceding script, initially Latin. Lossy
conversion keeps Latin metrics for incompatible mixed-script labels and note
marks. Explicit script overrides are unsupported.
[ODF script classification](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-style_script-type).

Named paragraph, character and cell styles resolve relative sizes and offsets
per script against their parent or family default (fallback 12 pt). Native
styles store the resolved values rounded to half-points. Relative values in
automatic/default styles, list-level relative sizes and simultaneous relative
size and nonzero offset require loss permission. The last case keeps the size.
Weights 400/700 map to normal/bold. Other numeric weights, oblique and fallback
lists need loss permission. The first family survives. Invalid weights fail.

Kerning and letter spacing inherit separately. Normal spacing resets to zero.
Physical spacing rounds to twips within ±22 inches. Pixels require loss
permission. Pinned Writer enables kerning at any nonzero native threshold.

`style:text-position` inherits offset and height together. Bare `super`/`sub`
uses automatic alignment and sizing. Numeric offsets use unscaled script height.
Omitted height is 58% for nonzero placement and 100% at baseline. Explicit
height with automatic alignment uses a 33% rise or 8% drop. Offsets and sizes
round once to half-points. Values outside ±22 inches or 1–1638 pt fail. Relative
placement binds at use sites, requiring a bound definition and compatible,
bound numbering labels. Defaults are Liberation Serif 12 pt, black, ordinary
text and zero paragraph spacing.

`style:use-window-font-color` selects automatic color. Local RGB overrides
inherited automatic color. The selector takes precedence when both are local.
Explicit false restores the bound RGB or default black.

#### Direction and paragraph spacing

Horizontal LTR and RTL inherit and reset. `page` selects LTR. Logical alignment
follows direction and physical alignment keeps its edge. Vertical or sideways
writing, automatic direction and RTL layout objects require loss permission.

Widow and orphan counts inherit independently. A pair of twos enables native
widow control. Counts at zero or one disable it. Other pairs need loss
permission and keep the inherited flag.

Contextual spacing suppresses adjacent margins when both paragraphs enable it
and share a named style or named parent. Local margins, explicit resets, and
automatic run and paragraph-mark formatting take precedence. Conditional
styles are unsupported.

Line height inherits as normal, proportional, fixed or minimum. Local
`fo:line-height` overrides minimum height and extra leading. Proportions
round to 1/240 of a line and lengths to twips. Nonpositive or unrepresentable
heights fail with `FormatLimit`. Font-independent spacing, pixels, standalone
extra leading and concurrent minimum/extra leading need loss permission.
Writer can clamp percentages below 50%.

Word uses paragraph-mark metrics for blank paragraphs and final empty lines.
Differences from Writer's paragraph defaults, whitespace, or break formatting
under font-dependent spacing require loss permission. This includes styled trailing
whitespace with different metrics. The fallback preserves breaks, whitespace
and formatting. Hidden marks stay editable. Joining paragraphs with different
properties or across source sections requires loss permission.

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

Native numbering supports nine levels, list headers, multiple paragraphs per
item, starts, restarts and continuation across gaps. The first direct paragraph
advances its counter. Items containing only sublists keep implicit ancestor
counters. Explicit continuation references override the continuation flag.
Numbering keeps named and automatic style scopes, inherited levels and
declaring-part font aliases. Extra level definitions require loss permission.
Active levels beyond nine or counters outside native bounds fail.

Word limits numbering names to 253 UTF-16 code units. Longer names require loss
permission and are shortened at a character boundary. Bindings, counters and
commas in names survive.

Labels support decimals, repeated Latin letters (a…z, aa, bb…), Roman
numerals, suppression and Unicode bullets. Modern alignment keeps indents,
margins, tabs, separators and fonts. Legacy width-and-position lists keep
alignment and minimum distance. Physical alignment with mixed directions in
one level and first-line offsets combined with reserved label space require
loss permission.

An empty label omits its separator and tab unless `NoNumberingShowFollowBy`
is enabled. Visible labels keep their separators. With
`TabAtLeftIndentForParagraphsInList=true`, both the hanging indent and the list
stop are available. Loss permission covers a later stop when Word mode 15 uses
an indent that the source skips, and body tabs between an ordinary stop inside
the hanging indent and a later list stop when the indent stop is disabled.
Authored tabs stay editable.

Named `number:num-list-format` templates keep literals and reordered or
repeated level placeholders. `style:num-list-format-name` overrides legacy
affixes and display level. The declaring part resolves names before common
styles. A suppressed counter or a reference above the current level contributes
no number. Literal-only labels survive. Numeric bullet placeholders and
literal percent-digit sequences require loss permission.

`loext:num-list-format` overrides legacy affixes and uses `%1%`–`%9%` markers.
A suppressed current counter keeps inferred outer affixes. A suppressed
ancestor removes literals through the next percent sign. Unavailable levels
stay literal with a warning. Trailing suppressed references, conflicts with
named templates and inline bullet formats require loss permission. Conflicts
keep the named format or the bullet. Word can drop repeated current-level
placeholders on save after renumbering.

Unavailable ancestor counters can use bound text while the current counter
stays live. Patterns beyond 31 UTF-16 positions, counting each numeric
placeholder once, require loss permission. So do patterns with more than nine
placeholders or a line feed. DOCX keeps the complete pattern. Word can truncate
long patterns, display excess placeholders literally or drop label line feeds.

Word keeps numeric labels together. Explicit `UnbreakableNumberings=false`
requires loss permission for bound labels that can break. The numbering stays
editable. With the setting absent, the output uses native numbering and Writer
can wrap labels in the source.

Affixed and supplementary-plane bullets use constant templates. Image labels,
synchronized letters (aa, ab, …), cross-level consecutive counters, item
overrides, numbered paragraphs, non-100% relative bullets and percent affixes
require loss permission. Item text remains intact.

### Headings

Headings retain outline levels 1–9. The document outline style controls labels
and layout, and heading style overrides share its counters. A missing ancestor
displays its start minus one under `UseOldNumbering=true` or a Writer
configuration without the flag. Its first actual heading uses the start.
Otherwise missing ancestors consume their initial values. Higher headings
reset lower counters. Suppressed counters stay put. Enabled restarts use the
specified start or zero. Inactive starts have no effect. Ordinary lists retain
their own counters for headings within them.

Paragraph defaults keep outline metadata. Existing ordinary paragraphs
explicitly suppress inherited levels. Extra outline definitions require loss
permission. Active headings above level nine fail. Heading IDs, conditional
styles and broader heading references remain outside the profile.

### Tables

Tables support grids up to 63 columns, rectangular merges, unmerged repeats,
nested tables and ordinary paragraph and list content. Out-of-grid or
overlapping merges, missing covered cells and repeated rows with vertical
merges fail. Missing trailing ordinary cells become empty. Repeated XML
identities keep their first copy and produce a warning.

Cell formatting resolves explicit cell parents, row defaults, column defaults
and family defaults, including resets. Paragraph and span overrides take
precedence over cell text properties. Table names become captions. Table
styles keep their identities. Row, column and cell styles store resolved
properties.

Layout retains physical widths, columns weighted within a fixed table width,
alignment, indents, row heights and splitting, contiguous initial headers,
fills, padding, basic borders and vertical alignment. The nearest fixed or
minimum row height applies independently. Optimal rows grow with content and
retain inherited minima. Fixed heights round to at least one twip. Heights are
limited to 31,680 twips.

Collapsing borders choose the wider edge using exact decimal lengths before
rounding. Side declarations override shorthand. Explicit double-border
components determine total width and map to Word presets. The physical stroke
order is independent of cell ownership. Unmatched components require loss
permission and use equal components. Pixel components also require loss
permission and use the generic width. Without explicit components, that width
divides equally among the two strokes and gap, within 0.25–12 pt each. Excess
comparison precision fails.

Word can draw competing partial borders separately. Each shared edge uses one
owner. Where merged cells prevent assignment, loss permission retains the
source borders on unresolved segments and still resolves independent edges.
Separating borders, table formulas and types, covered-cell content and styles,
noncontiguous headers and weights without a total width require loss permission.

## Pictures, pages and stories

### Pictures

Manifest PNG, JPEG and SVG bytes survive, including recognized unreferenced
members. Package IRIs accept escapes and ordinary dot segments. Validation
checks containers and SVG XML without decoding pixels or resolving resources.
The first supported alternative wins. SVG uses Office 2019+ binding and the
first later PNG/JPEG fallback if supplied.

Pictures support inline and paragraph/character/page anchors, fixed sizes,
selected reference areas, alignment, offsets, square/top-bottom/run-through
wrapping, stacking, mirrors, metadata and whole-image links. Repeats get
distinct IDs. A standalone first-page frame before body blocks uses the first
paragraph or a one-twip carrier. Later standalone page frames need explicit
page sequences.

`ImagePreferredDPI` controls the size of new Writer pictures. Zero and negative
32-bit values use the default. Positive values require loss permission and use
Word's insertion size while preserving existing pictures.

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
use intrinsic size and aspect ratio from PNG/JFIF density or 96 dpi with loss
permission. SVG-only frames without dimensions are omitted. Missing package
members and malformed containers fail. EXIF orientation and color management
are outside the profile.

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

#### Page starts and grids

Pages retain dimensions, margins, orientation, vertical alignment and supported
page number formats. The explicit default layout supplies defaults. Initial layout
and stories use the first-block master, falling back to Writer's last `Standard`
master. Nonempty `style:display-name` takes precedence over `style:name`.
Paragraph and table master assignments start pages even on repeats. Cell
assignments are inactive. Restarts require page starts. Inherited `auto` clears
breaks and restarts. Ordinary page breaks keep the section. Geometry changes, master
assignments, numbering resets and table boundaries retain section controls.
Later master-bound restarts use odd/even sections, parity pages, shared stories
and authored margins.

Word-compatible horizontal grids with explicit base height and zero ruby height
become editable section grids. Snap flags inherit and reset. Disabled grids clear
inheritance and omit validated cached options. Centered grids, ruby baselines,
visible or printed rules, and snapped body paragraphs with exact, non-100% proportional
or above-pitch minimum spacing require loss permission. The fallback keeps margins,
spacing and representable pitch. `MsWordCompGridMetrics=false` also affects CJK
metrics outside grids.

`TreatSingleColumnBreakAsPageBreak=true` turns break-before on later single-column
body paragraphs into editable page breaks. Initial and break-after controls
require loss permission. `false` requires loss permission for the document policy.
With `false` or an omitted setting, Writer leaves single-column breaks dormant.
An omitted setting requires loss permission where a dormant break applies to a body
block. The fallback keeps the current flow.
Supported multicolumn breaks stay native. `text:page-sequence` retains even blank
pages, masters, ordered page-anchored drawings and links between named frames.
It is incompatible with flowing body blocks. Unsupported drawings and anchors
require loss permission.

#### Margins, gutters and borders

Mirroring swaps side margins and gutters on even pages. Mixed policies keep
the first with a warning. Mirrored top gutters fold into the top margin with a
warning, preserving insets. Native margins subtract ODF's included gutter to
preserve body area and columns. `style:margin-gutter` and `loext:margin-gutter`
inherit through page defaults and reset at zero. Writing direction sets the side
unless `GutterAtTop` applies. Nonnegative gutters must fit their binding margin.
Geometry fits the 22-inch/twip limits. Negative margins warn and become zero.
Unsupported page flow requires loss permission.

Border widths and padding contribute fully to body insets. Solid, dashed, dotted
and supported double borders stay editable. Word uses one offset origin, with
padding for text-relative distances or margins for page-relative distances.
Incompatible offsets or unequal mirrored horizontal insets require loss permission. Body
insets stay exact and border distances can change. Equal black lower-right
shadows stay editable when offsets match each stroke within half a twip. Other
shadows require loss permission. A single unblurred physical shadow keeps its
insets when omitted.

#### Columns, sections and protection

Named sections keep bookmarks and region links. Equal columns/gaps and positive
weighted columns with adjacent indents become sequential native sections.
Nested unstyled sections use one column and restore enclosing columns. Native
sections flatten source nesting using the saved layout. Continuous and page
boundaries attach to paragraphs or a one-twip carrier after a table. Final
columns can restore directly. Native sections allow 32,767 columns and Word's
editor supports 45.
Unequal columns store an explicit count and fixed widths. Later margin or
gutter edits can resize weighted columns differently.
[Word's explicit count requirement](https://learn.microsoft.com/en-us/openspecs/office_standards/ms-oi29500/ef7027d4-e05d-473b-8777-dcc2aee91935).

Active separators require loss permission. Word centers solid black rules
between occupied columns. Width, pattern, position and extent can differ,
especially with asymmetric indents or page layouts. Disabled and zero-size
separators stay off. Column breaks take priority over separator-only changes.

Password-free protection keeps locked and editable body regions across text,
lists, tables and supported column boundaries. Declared or default policies
apply to each region, including nested exceptions, adjacent locks and terminal
locks. Word can split a nested range into independently unlocked fragments.
Password keys, empty ranges and cell, secondary-story or history protection
require loss permission.

Different automatic masters, side-only pages, outer indents, unbalanced
columns, conditional, hidden or linked sections, cell column/page changes and
incompatible boundaries require loss permission. Cached section text survives
without fetching links. Invalid, cyclic or missing references and
unrepresentable geometry fail.

#### Page backgrounds

One opaque full-page background becomes editable page color. Automatic
drawing-page fills linked by a master override local fills, warning on color
conflicts. `transparent`, drawing `none`, zero opacity and empty background
images without local fills clear the page. LibreOffice documents and those
declaring `PrintPageBackground` can use default paragraph shading as fallback
paint. Translucent fills become opaque in lossy mode. Mixed colors, border-clipped
fills, unqualified linked styles and nonempty background images require loss
permission. `PrintPageBackground` is inactive without paint. With paint it
requires loss permission and Word uses its application preference.

### Headers and footers

Native headers and footers retain ordinary/left/first variants and local links
and images. Missing variants use the ordinary story. Absent or disabled stories
clear inheritance, with disabled content preserved in unused parts. First-page
activation follows master changes. Continuous column sections inherit prior
stories. Paragraphs, lists, tables, pictures, headings and navigation use
declaring-part styles and separate heading counters.

Fixed and minimum story heights, body gaps, indents and dynamic spacing use
native margins, borderless tables and one-twip carriers. Extents must leave
positive content and body height. Nonzero outer margins, borders, backgrounds,
padding, page or column controls, notes and variable updates in stories require
loss permission. Automatic next-master changes to different stories are unsupported.

### Footnotes and endnotes

Body notes keep editable references and cross-story links, separate parts,
custom marks, supported number formats and starts, continuous numbering and
footnote page restarts. Defaults start at one, with decimal footnotes at the
page bottom and lower-Roman endnotes at the document end. Repeats get distinct
IDs and bodies. Custom marks leave the counter unchanged.

`text:citation-body-style-name` styles the body reference and
`text:citation-style-name` styles the note mark. Existing paragraphs keep
inherited styles. The unmapped `text:default-style-name` governs new notes.
Files with a LibreOffice `meta:generator` use a zero-based start offset.
Page restarts begin at one. Other inputs use the declared first number.

`NoGapAfterNoteNumber=true` uses native spacing. A visible automatic hanging
number gap requires loss permission and retains the note, indent and authored
whitespace. Writer's `FootnoteInColumnToPageEnd` places footnotes
across single-column pages with multicolumn sections. This uses Word mode 15
and one note column per section. Multicolumn pages, positive hyphenation
zones, disabled external leading or enabled page-start spacing require
loss permission with this policy.

Section/chapter configurations, note masters, affixes, synchronized letters
and continuation notices require loss permission, as do nested notes or
notes in headers and footers. Inline pictures survive. Floating pictures
become inline with loss permission. Shapes, groups and text frames retain
only ordinary label text with loss permission.

Complete page-layout separators preserve solid or disabled paint, RGB,
thickness, alignment, spacing and 0–100% body-relative width in 0.1% steps.
The first selected body layout chooses the rule for ordinary and continued
notes, even with no notes yet. Conflicting layouts, patterns, incomplete
declarations and unsupported percentages require loss permission.
Zero maximum footnote-area height is unbounded. Finite caps are unsupported.

## Comments

Main-story comments include points and ranges that cross paragraphs and tables. Each repeated
occurrence gets its own body and ID. Comment paragraphs and lists retain supported spans, links,
bookmarks, fields and PNG/JPEG/SVG pictures. Resolved character formatting stays fixed when
native styles are edited.

Authors, initials and typed dates retain their authored values or absence. Limits are 255 UTF-16
units for authors, nine for initials and four-digit positive years. Excess values fail. Hour 24
maps to the next midnight, preserving fractions and offsets.

Range pairs must be unique and stay in one story. Point names may repeat, and unmatched ends are
ignored. Across repeat boundaries, extra starts become points and extra ends are omitted with a
warning. Comments within notes, headers, footers or other comments require loss permission, as do
other block content, box geometry, initially open boxes and date display captions.

## Tracked changes

Insertions and paragraph-based deletions in the main story and notes keep editable revisions and
[authored attribution](#comments). Paragraph marks keep joins and restored breaks across whole
paragraphs and repeated cells. Inactive deleted content retains supported spans, links, fields and
PNG/JPEG/SVG pictures. Editors may add a caret paragraph to an empty current story.

Writer table-row deletions retain the editable row and its cell text histories when
every cell is a single paragraph with one deletion of character data and all share
the same attribution. Tracked row insertions retain the row and its inline insertions
when the first cell's insertion ends in Writer's single U+200D carrier and the
remaining cells are empty or carry one plain insertion with the same attribution.
The U+200D character remains in the cell text. Both mappings cover unmerged,
unrepeated, non-header body rows. Other structural row histories require loss
permission and keep supported cell text history.

Character-format changes with a prior text style use native run-property revisions within one
ordinary paragraph. Rejecting a revision restores the prior run properties. A source change can
split into independently editable native records for runs and paragraph marks.

`text:track-changes` controls future recording and defaults to true. `ShowRedlineChanges` controls
markup visibility independently and defaults to shown. Empty `RedlineProtectionKey` leaves
tracking unlocked. A nonempty key enables recording and requires loss permission to omit its lock.
Marks without a declaration in their text scope are ignored.

Ranges must balance within a story. Crossing repeats, overlapping paragraph-mark attribution,
empty or unattached definitions, unsupported formatting history, comments on changes, tracking
inside comments or page stories, mixed or overlapping histories, and structural changes require
diagnosed fallback. Deleted bookmark, note and variable bindings are omitted with a warning.

## Fields, properties and indexes

Fields retain authored caches. Live fields request recalculation. Fixed fields
stay locked. Invalid flags, typed values or markup in character-only fields fail.

| Source field | Native mapping and limits |
| --- | --- |
| Page number/count | `PAGE`/`NUMPAGES` with numbering switches. Adjacent or adjusted pages use diagnosed caches. |
| Bookmark/note reference | `REF`/`PAGEREF`/`NOTEREF` for text, citation, page or direction, including forward targets. Missing targets or unsupported formats use diagnosed caches. |
| Date/time | `DATE`/`TIME` with scoped Gregorian pictures, language and color. The cache is independent of optional typed XML values. |
| Metadata | Native built-ins or `DOCPROPERTY`, with fixed/live state and caches independent of optional `meta.xml`. [Document properties](properties.md) |
| Simple string variable | Main-body `SET` assignments. Display/getter `REF` binds to the last preceding `SET`. |
| Static string user variable | `docVars` and `DOCVARIABLE`, including getters across stories. |
| Basic sequence | `SEQ` increment, repeat or nonnegative reset with Arabic, Roman or Latin numbering. Named value, page and direction use bookmarks and `REF`/`PAGEREF`. |

Page and reference fields work in body content, spans, links, lists, cells,
secondary stories and notes. Repeated identities resolve to their first
copy with a warning. Temporal pictures accept two- or four-digit years,
numeric/textual months, days, weekdays, hours, minutes, seconds and AM/PM.
Picture literals and field arguments escape separately. Adjustments,
alternate calendars, elapsed or fractional seconds, automatic ordering,
conditional styles and apostrophes in literals use caches.

Simple variables take literal strings. Sequences take basic ODF/OpenOffice
expressions. Computed, numeric and temporal variables, chapter-dependent
sequences, caption/chapter projections and interactive input use caches.
Updates outside the main body or in omitted structures invalidate definitions.
Getters outside the body or before assignment use caches. Missing or
duplicate declarations and type conflicts fail. Hidden setters and case-safe
aliases keep bindings independent of caches. Editing a `SET` updates its
`REF` fields. Inserting another setter preserves existing bindings.

Document-wide TOCs use headings, named paragraph styles or both. Heading fields
keep outline bounds, applied outlines and hyperlinks. Style fields include
automatic and contextual variants. Comma-separated names and levels must
fit Word's 255-character argument. Regeneration uses its list separator.
Mixed fields use the outline levels of the styles bound to paragraphs.
The source heading levels and native style levels must agree within the
selected depth. A heading selected by both rules uses its outline level.
Style classes, ambiguous names, `Normal`, secondary-story styles and levels beyond the
contents depth or Word's nine-level limit need loss permission. Marks, chapter
scope, margin-relative entry tabs, other index families,
nested/story/cell indexes and non-paragraph caches also need loss permission.
Disabled style selectors have no effect. Word's `Normal` includes unstyled paragraphs.

Entry templates apply at levels selected by headings or named styles. They
support linked text, dotted right-edge page numbers and one range of levels
without page numbers. Matching outlined styles support decimal
chapter numbers followed by a space. Generated styles share the Word TOC level
names and inherit compatible source formatting. Styles with custom tab stops
copy their formatting to the generated style so Word supplies the right-edge
tab. When the first saved entry has a custom stop, it must be a single dotted
right tab for page-number regeneration. Conflicting level styles and other
entry recipes need loss permission.
LibreOffice TOCs can reference built-in `Contents` and `Index Link` styles
before they are saved. Missing built-ins use Writer's `Index` inheritance and
5 mm indent steps. Declared styles keep their authored formatting.

TOC titles stay outside the field. A nonempty creation title needs loss permission.
Caches keep text, tabs, formatting, links
and nested fields, including stale entries. Fields start unlocked and clean.
An empty cache gets a one-twip carrier. Unsupported generation keeps the
supported cache as ordinary content. Index protection follows section protection.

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
