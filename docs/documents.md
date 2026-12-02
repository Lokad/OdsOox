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
| `FieldAutoUpdate` | Inactive without refresh-dependent fields. Manual refresh preserves caches for body text bookmark references, simple variables, sequences and sequence-value references. | Automatic editing refresh, secondary stories or manual refresh mixed with live pagination or metadata fields. |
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
collapses. Explicit spaces, tabs and breaks stay significant. Writer's
`loext:marker-style-name` maps supported properties to the native paragraph mark
separately from body text. Explicit list-level formatting wins. Numbered marker positions, unmatched
bullet weight or posture, and striking an automatic list tab need loss permission.
Text and supported properties survive.

| Feature | Editable mapping | Cases requiring loss permission |
| --- | --- | --- |
| Ruby | Above-base guide with alignment and formatting. | Otherwise supported bases with characters and edge or interior tabs keep the base, tabs and guide editable with different positioning. Below-base guides move above. Tabbed bases without characters or bases with unsupported content such as links, fields, line breaks or nested ruby keep ordinary base content and omit the guide. |
| Two-line text | One group across adjacent formatted runs, without brackets or with matched `()`, `[]`, `<>` or `{}`. Requires Word mode 14 or later. An unbound East Asian face uses the Latin face. | Other brackets are omitted. Word displays unbroken Latin words and digits on one reduced line. |
| Kumimoji | Combines up to five leading Han, kana, Bopomofo or fullwidth Latin letters and digits at one size. Later text stays ordinary. | Keeps ordinary text for unmapped glyphs, incompatible tracking or positioning, or markup within the prefix. |

- **Visibility.** `text:display` keeps editable hidden (`none`) and visible
  (`true`) text, plus `condition` with `text:condition="none"` and inherited
  resets. Fields and sections have separate controls.
- **Case.** `fo:font-variant` keeps normal and small caps. `fo:text-transform`
  keeps uppercase and resets for ordinary Latin, Greek, Cyrillic, Armenian
  and fullwidth letters, including Turkish dotted I. Sharp S, Georgian,
  ligatures and accented Greek in Greek-language runs are outside the profile.
  Lowercase, capitalization and active transforms with small caps require
  loss permission. Small caps survive. `SmallCapsPercentage66=false` keeps
  Word's 80% display. The 66% policy requires loss permission.
- **Emphasis.** `style:text-emphasize` uses ODF script ranges for Asian-only
  filled circles above or below, hollow circles and accents above, and `none`
  resets. Calligraphic dots, hollow circles or accents below, and active
  mixed-script label emphasis require loss permission. Pinned Writer drops
  added filled-circle marks on DOCX save.
- **Background.** Text and paragraph RGB fills and transparent resets inherit
  separately from cell shading, including in headers, notes and labels.
  Images and `draw:fill` require loss permission and leave any solid color.
  Pinned Writer can ignore an automatic paragraph's transparent reset over
  a colored parent.
- **Opacity.** `loext:opacity` and legacy `draw:opacity` use Word 2010 text fills
  and mode 14 for 0–100% in 0.001% steps. Automatic color's 0% sentinel stays
  opaque. Explicit RGB at 0% stays stored and invisible. Opacity-only styles
  bind color at use sites. Labels need a bound foreground. Editors can ignore
  opacity, freeze automatic fills on export or reset opacity on color edits.
- **Relief, outline and shadow.** Embossing, engraving, outline and resets
  stay editable. `fo:text-shadow` keeps one shadow with signed physical
  offsets, optional blur, and sRGB or resolved foreground. `none` resets it.
  Outlines can coexist with shadows and carry opacity on the stroke. Conflicts
  require loss permission. Opacity displaces relief and retains any outline.
  In the absence of opacity, relief overrides outline and shadow. Lossy
  conversion keeps the first stacked shadow, uses supplied sRGB fallbacks for
  ICC and uses black for automatic foreground. Relative or device-dependent offsets and system
  colors require omission. Pinned Writer uses a preset shadow.

### Styles and fonts

Named parents resolve within their family. Automatic styles and aliases resolve in
their declaring part. Font aliases can fall back from content.xml to styles.xml.
Missing references, duplicates and inheritance cycles fail.

Named paragraph next styles accept forward references and cycles, including self-links.
Omission continues the same style. Automatic paragraphs use their common parent's link.
Explicit automatic or nonparagraph links require loss permission. Named paragraph
styles keep parent links and inherited vertical margins, subject to explicit resets
and local automatic margins. Other properties keep resolved values.

Word style names need 1–253 UTF-16 units, with no surrounding whitespace, tabs, carriage
returns or ASCII commas. Invalid names and exact duplicate named paragraph labels require
loss permission. A matching source key or the first declaration keeps a duplicated label.
Generated replacements fit the same limits and keep bindings. Table captions keep their
authored names. Writer's canonical `Heading`, `List`, `Caption` and `Index` paragraph
classes use native style identities. Other named classes require loss permission.

Faces and direct script-specific names carry roman, swiss, modern, script, decorative and
fixed/variable pitch hints. Direct hints need a name on the same property element.
Matching names merge complementary hints. Conflicts keep the first native hint or the
alias with loss permission. System-family selection is unsupported. A usable embedded
font can supply a blank or omitted family. A missing family with no usable source requires
loss permission and uses direct or inherited selection.

Embedded static TrueType and CFF OpenType keep bytes, aliases, permissions, subsets and
regular/bold/italic/bold-italic bindings. The font supplies missing family names, linking
flags and character maps. Explicit descriptors must agree. Container bounds and checksums
are validated without decoding glyphs. Unused assets stay unbound. Identical alternatives
share a binding. Competing assets keep their files and warn about selection. Variable/CFF2
fonts, collections, web-font containers, unsupported descriptors and fonts lacking a Unicode
family or Unicode/symbol map require omission. Editors can rewrite fonts on save.

### Character and paragraph formatting

| Formatting | Supported subset |
| --- | --- |
| Runs | Latin/East Asian/complex font families or aliases, 1–1638 pt sizes, bold/italic and resets, RGB/automatic color, underline, single and double strikethrough |
| Run placement | Superscript/subscript, percentage offsets, relative heights and baseline resets |
| Paragraphs | Horizontal LTR/RTL direction, alignment, spacing, indents, mixed-script autospace, keep controls and paired widow/orphan limits |
| Tabs | Left/center/right stops, explicit dot alignment with Latin `en-US`, native leaders and global default interval |
| Lengths | pt, in, cm, mm, pc, rounded to half-points/twips |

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

Explicit double-border inner stroke, gap and outer stroke widths set the paragraph inset
and override the generic width. Equal and matching thin/thick presets stay editable.
Other combinations use an equal double border of similar total width with loss permission.
Components are inactive on other strokes. Pixels use the generic double-border width
with a warning.

Black, unblurred lower-right shadows stay editable when both offsets match all four
single-line border widths. Other shadows are omitted with loss permission. Widths outside
Word's editing choices keep their authored size in the package with loss permission.

### Text flow

#### Indents and numbering

With `AutoFirstLineIndentDisregardLineSpace=true` or no Writer configuration,
`style:auto-text-indent` uses editable first-line indents of one character in Japanese or Korean
and two in other supported languages. Resets restore inherited or explicit lengths. A present
configuration with the flag off or omitted uses line spacing. That mode, independently styled
runs, opaque leading content, numbered starts and drawing labels need loss permission.

Line numbering supports left decimal labels, intervals of 1–100, positive offsets up to 22 inches,
continuous or per-page restarts, and a named character style. The interval defaults to 5.
Word positions labels automatically at zero. An explicit offset that rounds to zero uses one twip
(0.05 pt) with loss permission. When an enabled configuration omits the offset, Writer hides the
labels and conversion leaves numbering off with loss permission.

Paragraph inclusion inherits and resets. `text:line-number` applies when its group enables numbering.
An explicit disabled configuration requires loss permission. Word drops its dormant parameters
on save and uses native defaults when re-enabled. Local restarts, other margins or formats, skipping
empty lines, counting text boxes, separators and native role collisions require loss permission.
Editors paginate and can count empty paragraphs at section changes differently.

#### Hyphenation

Automatic hyphenation inherits by paragraph and story. Resets and unselected paragraphs remain
disabled. Enabled paragraphs must agree on each document-wide policy.

| Property | Supported values |
| --- | --- |
| `fo:hyphenation-ladder-count` | `no-limit` (default) or 1–65,535 consecutive lines. |
| `loext:hyphenation-no-caps` | Allow (default) or prevent hyphenation of all-capital words. |
| `loext:hyphenation-zone` | `no-limit`, omission (both native zero), or 1–31,680 twips. Word substitutes 360 twips for zero and drops it on reexport. Positive zones require Word mode 12 or 14. |

Lossy conversion drops conflicting policies. Unused styles and generated paragraphs are inactive.
Character, table and list-label policies and unmapped limits need loss permission. Writer's default
paragraph limits are accepted while hyphenation is inactive in paragraphs and labels. Either
`HyphenateURLs` value needs loss permission with automatic hyphenation. Links, text and native
hyphenation survive. Breaks depend on editor dictionaries.

`fo:hyphenation-keep` supports `auto` and single-column `page`. For columns use
`loext:hyphenation-keep-type="column"`. The policy moves the word or, with
`loext:hyphenation-keep-line="false"`, the whole line. Active policies must agree and require Word
mode 15. With loss permission, keeping takes precedence over positive zones, disabled external
leading and enabled page-start spacing. Page-only keeping outside single-column pages needs loss
permission. Writer treats it as column keeping and moves the line by default.

#### Tabs

Custom sets replace inherited stops, including with an empty set. Positions default to the leading
indent. Word permits 64 records per set including clears, within ±22 inches after resolution.
Paragraph defaults can select the outer margin with `text:relative-tab-stop-position` and set
the global interval with `style:tab-stop-distance`. The ODF 1.4 position setting overrides a
conflicting legacy flag with a warning. Ordinary styles ignore both attributes. Cell-default
intervals need loss permission. `loext:tab-stop-distance="0"` on the default graphic style uses
the global interval for drawing labels. Other placements and positive extension values need loss
permission.

`TabOverflow` applies to custom stops. `TabOverMargin` and `TabOverSpacing` also apply to automatic
stops. Applicable settings need loss permission even if a later edit first activates the custom
stop. The fallback keeps tabs and stops. Zero intervals with active tabs or shifted grids also
need loss permission and keep the interval.

Character alignment supports `.` with explicit `en-US`. Other delimiters need loss permission.
Word uses the host separator for tabs and `decimalSymbol` for fields. Dot, hyphen, underscore
and middle-dot leaders override line style. Solid, dotted and dashed single lines map to native
leaders. Other patterns, double lines, colors and widths need loss permission.
[Host separator](https://support.microsoft.com/en-gb/word/use-decimal-tabs-to-line-up-numbers-with-decimal-points) ·
[DOCX `decimalSymbol`](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.decimalsymbol)

#### Language and text metrics

`text-autospace` (`none`/`ideograph-alpha`), `style:line-break` (`normal`/`strict`) and
`style:punctuation-wrap` (`simple`/`hanging`) inherit and reset independently. Punctuation depends
on language. Pinned Writer ignores off requests for autospace and line breaks and reverses hanging
flags.

Latin, East Asian and complex-script font and language slots inherit separately. Full RFC tags
take precedence. Numbering needs complete locales. Country or script without language needs loss
permission. On Writer's default graphic style, paired `none` language and country fall back to
inheritance with a warning when both script and full tag are absent.

Complex runs use Word's distinct size, weight and slant with an initial size of 12 pt. East Asian
metrics use separate runs and styles. Unmapped scalars follow the preceding script, initially
Latin. Mixed-script labels and note marks with incompatible metrics use Latin with loss permission.
Explicit script overrides need loss permission.
[ODF script classification](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-style_script-type)

Named paragraph, character and cell styles resolve relative sizes and offsets against their
script-specific parent or family default (12 pt fallback). Native styles store half-points.
Relative values in automatic or default styles, list-level relative sizes, and simultaneous relative
size and nonzero offset need loss permission. The last case keeps size. Weights 400/700 map to
normal/bold. Other numeric weights, oblique and fallback lists need loss permission. The first
family survives. Invalid weights fail.

Kerning and letter spacing inherit separately. Normal spacing resets to zero. Physical spacing
rounds to twips within ±22 inches. Pixels need loss permission. Pinned Writer enables kerning at
any nonzero native threshold.

`style:text-position` inherits offset and height together. Bare `super`/`sub` uses automatic
alignment and size. Numeric offsets use unscaled script height. Omitted height is 58% at nonzero
placement and 100% at baseline. Explicit height with automatic alignment uses a 33% rise or 8% drop.
Offsets and sizes round once to half-points. Outside ±22 inches or 1–1638 pt fails. Relative placement
requires a bound definition and compatible bound numbering labels. Defaults are Liberation Serif
12 pt, black, ordinary text and zero paragraph spacing.

`style:use-window-font-color` selects automatic color. Local RGB overrides inherited automatic
color. A local selector wins over local RGB. Explicit false restores the bound RGB or default black.

#### Direction and paragraph spacing

Horizontal LTR and RTL inherit and reset. `page` selects LTR. Logical alignment follows direction.
Physical alignment keeps its edge. Vertical or sideways writing, automatic direction and RTL
layout objects need loss permission.

Widow and orphan counts inherit separately. A pair of twos enables native widow control.
Counts at zero or one disable it. Other pairs keep the inherited flag with loss permission.

Contextual spacing suppresses adjacent margins when both paragraphs enable it and share a named
style or parent. Local margins, explicit resets, and automatic run and paragraph-mark formatting
take precedence. Conditional styles are unsupported.

Line height inherits as normal, proportional, fixed or minimum. Local `fo:line-height` overrides
minimum height and extra leading. Eligible ordinary body paragraphs inherit fixed height or
proportional height above single spacing through a named style or a top-margin-only automatic
child. Explicit line-height overrides stay direct. Proportions round to 1/240 of a line and
lengths to twips. Nonpositive or unrepresentable heights fail with `FormatLimit`. An exact zero
length in standalone `style:line-spacing` resets to normal. Other extra leading, nonzero pixel
lengths, font-independent spacing and concurrent minimum and extra leading need loss permission.
Writer can clamp percentages below 50%.

Word uses paragraph-mark metrics for blank paragraphs and final empty lines. Differences from
Writer's paragraph defaults or break formatting under font-dependent spacing, including differently
styled whitespace, require loss permission. The fallback keeps breaks, whitespace and formatting.
Hidden marks stay editable. Joins across source sections or with different paragraph properties
need loss permission.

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

Manifest PNG, JPEG and SVG bytes survive, including unreferenced images.
Package IRIs allow escapes and ordinary dot segments. Validation checks containers
and SVG XML without decoding pixels or resolving resources. Missing members and
malformed containers fail. The first supported alternative wins. SVG uses Office
2019+ binding and the first later PNG/JPEG fallback if supplied.

Pictures keep inline, paragraph, character and page anchors, fixed sizes, selected
reference areas, alignment, offsets, square, top-bottom and run-through wrapping,
stacking, mirrors, metadata and whole-image links. Repeats get distinct IDs.
Standalone first-page frames before body blocks use the first paragraph or a
one-twip carrier. Standalone frames on later pages need explicit page sequences.

Nonpositive 32-bit `ImagePreferredDPI` uses the default. Positive values require
loss permission and use Word's size for new pictures. Existing pictures stay intact.

| Picture effect | Native mapping and limits | Cases requiring loss permission |
| --- | --- | --- |
| Baseline shift | Combines with text shift within ±22 inches. | |
| Opacity | Inherits and resets, multiplying pixel alpha by 0–100% at 0.001% precision. | |
| Raster color | Standard mode, 100% gamma, zero brightness, contrast and channel adjustments, inversion off. | Active adjustments, including the watermark approximation below. |
| Crop | PNG/JPEG with density and no EXIF keep signed physical insets rounded to 0.001% of image size. `auto` resets. Crops leaving no visible area fail. | SVG, missing density or EXIF lose the crop. |
| Transform | Ordered translation and rotation for fixed-size, run-through pictures with page-relative offsets. | Other anchors, group members, scale and shear. |
| Shadow | Inherited `draw:shadow` visibility, RGB, opacity and signed offsets. Visible shadows need color and both offsets. Inline flow reserves extents at nonzero picture and shadow opacity. | Blur and `style:shadow`. |
| Wrap contour | Fixed-size floating rasters keep one polygon or straight-edged path inside the original bitmap, with implicit closure, outside or full wrapping and the authored wrap side. Pixel coordinates use the original bitmap. Physical coordinates require encoded density. | Crop, mirrors, contour recreation, curves, multiple rings or unsupported placement lose the contour. |
| Contour paint | The outline clips image paint unless `NoClippingWithWrapPolygon=true`. Word stores paint and wrap geometry separately. | |

With loss permission, fixed-size ungrouped body pictures anchored to a paragraph can
approximate a directly styled watermark using editable brightness and contrast. The
automatic style must have no parent or conflicting effects. The picture keeps its opaque
8-bit RGB PNG bytes, with full opacity and no ancillary chunks, interlace, crop or transform.

External, base64 and other media, picture text, frame objects, conditional mirrors
and dynamic wrap require loss permission. Missing dimensions use intrinsic raster
size and aspect ratio from PNG/JFIF density or 96 dpi with loss permission. Lossy
conversion omits SVG-only frames missing either dimension. EXIF orientation and
color management are outside the profile.

### Shapes and text frames

Word 2010 and later can edit rectangles with or without circular rounded
corners, full circles and ellipses, straight lines, and enhanced rectangles
with full rectangular paths, full text areas and standard connection sites.
Enhanced rectangles include Writer's literal view-box form and imported width and height guides. Shapes use the
[anchors and wrapping for pictures](#pictures). Nested groups keep member order,
geometry, names, alternative text and embedded pictures. Labels keep paragraphs,
supported styles, spans, links, spaces, tabs and line breaks. Solid fills and
strokes, opacity, line width, and supported shadows and text insets survive.
Empty or collapsed groups, independent child anchors, group style effects,
transforms and other contours require loss permission.

Grouped connectors preserve straight routes, orthogonal routes up to five segments,
and one to four open cubic segments matching a DrawingML preset within 0.02 mm
per control-point axis. Endpoints attach to side midpoints of ordinary sibling
rectangles. Explicit sides allow two twips per axis of Writer rounding. Inferred
sides need a unique match within 0.01 mm per axis. The saved route keeps its
coordinates. Word reroutes after edits. Tested Writer DOCX imports lose live
attachments.

Routing distances and unresolved endpoints require loss permission. The saved
route and qualified sites survive. With loss permission, standalone connectors
retain straight endpoint geometry as editable lines and single open paths as
freeforms. The same lossy fallback keeps a single open cubic path outside the
presets. These fallbacks lose routing and attachments. Inline Writer paths with missing
start coordinates use the saved baseline when the end displacement agrees. Two
standard rectangle sites in the same paragraph can establish a common
translation for a free-floating path with fixed paragraph offsets. On single-column pages with fixed margins,
square-wrapped paths can keep horizontal overhangs outside the native wrap box.
Unsupported routes are omitted with a warning.

Text frames keep fixed widths, fixed or content-sized heights, inline or floating
placement, solid backgrounds, uniform borders and padding. Fixed frames can join
groups. Frame stories retain supported paragraphs, lists, tables, links and inline
pictures. With loss permission, directly attached pictures in a fixed run-through
frame can keep offsets from the frame, its content area or horizontal margins
when required insets are known. Pictures on the frame's side of body text share an
editable group with native resizing and stacking. Separate layers use independent
anchors if the paragraph-anchored frame has explicit offsets. Moving the frame
leaves those pictures in place. Other floating pictures need loss permission and
become inline, with a separate paragraph for a standalone picture.

In the single-column body, Word can size unbounded, nonwrapping frames to their
text using Word's available width and font metrics. With loss permission,
nonwrapping text in a fixed-width frame wraps to preserve the width. Other
diagnosed sizing cases retain the editable frame and content, including variable
width bounds, tables or manual line breaks in automatic-width frames, and the
`FrameAutowidthWithMorePara` editing rule. Under that rule, existing multiple
paragraphs use the container width. Equal positive bounds can define a fixed width
or height. Auto-height starts with a positive extent for text and padding. With
loss permission, auto-height omits caps and uses positive minima as initial heights.

Named floating frames with fixed dimensions form editable chains within the body
or within one header or footer. Continuations may have an empty placeholder
paragraph. Unmapped chains require loss permission and keep separate frame stories.
Repeated linked frames require loss permission. Only the first expanded copy
retains its chain binding. Nested text boxes require loss permission.

### Equations

Inline formula objects become editable Word math from inline MathML or a manifest-declared
formula directory linked from the frame. Identifiers, numbers, fixed operators, text, rows,
fractions, roots, scripts and common fixed or stretchy delimiters survive. Writer's StarMath
notation must match the supported MathML presentation, including spelling of explicit `func`
names. Supported notation includes quoted text with escaped quotes, decimal and scientific
numbers, infinity, Greek names, unary signs, square and indexed roots, and Latin trigonometric,
exponential and logarithmic keywords. Juxtaposition preserves grouping, including a function
followed by a differential.

MathML tokens and `mstyle` support normal, italic, bold and bold italic. StarMath `bold`,
`nbold`, `italic` and `nitalic` scope weight and slant independently. MathML sans-serif and
monospace variants use native alphabets where available, with editable text runs for other forms.
StarMath `font serif`, `font sans` and `font fixed` scope identifiers, numbers, function names and
quoted text. Greek symbols and operators keep native math styling. Formula settings supply font
names when declared. Liberation Serif, Liberation Sans and Liberation Mono map to Times New Roman,
Arial and Courier New, respectively. Word rendering of other retained names depends on font availability.

Foreground colors in MathML and StarMath apply to editable tokens and native marks, including
fraction rules, radicals and delimiters. StarMath RGBA retains transparency. Separately colored
delimiter marks become editable literal operators with loss permission. MathML point and
percentage sizes and StarMath `size` scopes use native half-points. Fractions and scripts retain
explicit operand sizes. Relative StarMath sizes use declared formula base and script sizes or
Writer defaults.

Right-side scripts accept `rsub`/`rsup` or `sub`/`sup` in either source order. One pair per side
and ordinary centered scripts support mixed placements and missing slots on either side.
`mfenced` and expanded operator rows retain paired or one-sided fences and uniform separators,
including StarMath `mline`. Mixed separators remain editable literal tokens with a diagnostic.
Fixed and growing edges retain independent sizes, including nested pairs.

Fractions retain bars, zero thickness or bevels. Custom thickness or argument alignment requires
loss permission. StarMath `over`, `frac` and `wideslash` preserve grouping. `binom` keeps two
editable stacked rows. `/` and `slash` use editable linear fractions. Multiplication, division
and fixed reverse slashes retain glyphs and grouping. With loss permission, `widebslash` keeps both
operands with a fixed reverse slash. MathML `mphantom` and StarMath `phantom` reserve space for
editable hidden expressions.

MathML tables become editable matrices with empty cells padding short rows. Consistent table,
row and cell declarations set column alignment. Conflicts use the table default with a diagnostic.
StarMath stacks and centered `newline` lines use equation arrays. Uniformly left- or right-aligned
lines use a one-column matrix. Every authored line stays editable, including blank lines.
Stack alignment overrides, spanning cells and labeled rows require loss permission.

Fixed hats, dots and tildes, stretched vector arrows, and spanning overlines and underlines
stay editable. Stretched hats and fixed-width vectors require loss permission. Word limits hat
width and stretches vector arrows. Stretching overbraces and underbraces use native grouping
characters with editable upper or lower annotation limits. The StarMath verifier checks brace
direction and both operand scopes.

Grouped sums, products and integrals retain editable operands and bounds. Word uses n-ary
operators for side bounds and limit elements above or below inline operators. Mixed bounds
preserve their positions. `lim`, `liminf` and `limsup` retain lower bounds and grouped operands.
StarMath `from` and `to` bounds stay vertical.

Fixed dimensions, custom offsets, floating placement, other stretching and formula-specific
formatting without a native mapping require loss permission. Supported expressions then use Word's
inline layout. With loss permission, conversion omits the editable equation for unverified StarMath
or unsupported MathML structures and keeps any supported frame preview. The converter diagnoses
object settings and display behavior outside this profile.

### Pages and sections

#### Page starts and grids

Pages retain dimensions, margins, orientation, vertical alignment and supported
page number formats. An explicit default layout sets defaults. The first-block
master selects initial layout and stories, falling back to Writer's last
`Standard` master. Nonempty `style:display-name` overrides `style:name`.
Paragraph and table masters start pages even on repeats. Cell assignments are
inactive. Restarts require page starts. Inherited `auto` clears breaks and
restarts. Ordinary page breaks keep the section. Geometry changes, master
assignments, numbering resets and table boundaries keep section controls. Later
master-bound restarts use odd/even sections, parity pages, shared stories and authored margins.

Word-compatible horizontal grids with explicit base height and zero ruby height
stay editable. Snap flags inherit and reset. Disabling a grid clears inheritance
and omits validated cached options. Centering, ruby baselines, visible or printed
rules, and snapped body paragraphs with exact, non-100% proportional or
above-pitch minimum spacing require loss permission. Margins, spacing and
representable pitch survive. `MsWordCompGridMetrics=false` also affects CJK
metrics outside grids.

`TreatSingleColumnBreakAsPageBreak=true` keeps a native column break before a
qualified later body paragraph. It starts a page in one column and the next
column after widening. Leading single-column breaks, single-column break-after
at a body boundary and column breaks before tables require loss permission.
With `false` or omission, single-column breaks stay dormant. Loss permission is
required for `false`, or for omission at an affected body boundary. The fallback
keeps current flow. Supported multicolumn breaks stay native.

`text:page-sequence` retains blank pages, masters, ordered page-anchored
drawings and named-frame links. Flowing body blocks are incompatible.
Unsupported drawings and anchors require loss permission.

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
notes in headers and footers. Inline pictures survive. With loss permission,
floating pictures become inline. Fixed-size, opaque solid rectangles at the inline
baseline retain their paint and size as SVG pictures when they have no label,
stroke, shadow or transform. Other shapes, groups and text frames keep ordinary
label text with loss permission.

Complete page-layout separators preserve solid or disabled paint, RGB,
thickness, alignment, spacing and 0–100% body-relative width in 0.1% steps.
The first selected body layout chooses the rule for ordinary and continued
notes, even with no notes yet. Conflicting layouts, patterns, incomplete
declarations and unsupported percentages require loss permission.
Zero maximum footnote-area height is unbounded. Finite caps are unsupported.

## Comments

Main-story comments support points and ranges, including ranges across paragraphs
and tables. Each repeated occurrence gets its own body and ID. Paragraphs and
lists retain supported spans, links, bookmarks, fields and PNG/JPEG/SVG pictures.
Resolved character formatting stays fixed when native styles are edited.

Authors and initials are limited to 255 and nine UTF-16 units, respectively.
An absent author becomes an empty string. Initials and typed dates retain their
values or absence. Dates require four-digit positive years. Hour 24 becomes the
next midnight, preserving fractions and offsets. Values exceeding these limits fail.

Range names must be unique, and each range stays in one story. Point names may
repeat and unmatched ends are ignored. Across repeat boundaries, extra starts
become points and extra ends are omitted with a warning. Comments anchored in notes, headers,
footers, text frames or other comments require loss permission and are omitted. Unsupported
blocks, box geometry, initially open boxes and date captions also require loss permission.

## Tracked changes

Insertions and paragraph-based deletions in the main story and notes retain
editable revisions. The required author and typed date follow the
[comment limits](#comments). Paragraph marks preserve joins and restored breaks
across paragraphs and repeated cells. Deleted content retains supported spans,
links, fields and PNG/JPEG/SVG pictures. Editors may add a caret paragraph to an
empty current story.

Visible default headers and footers retain local text insertions and inline
paragraph deletions in ordinary paragraphs, including changed paragraph marks.
Their histories remain independent of the body and each other. Word uses one
future recording setting for the document. A conflicting page-story setting
requires loss permission and keeps the mapped history with the document setting.

Native row revisions cover unmerged, unrepeated, non-header body rows with
`loext:text-changes-only=false`. Deletion requires one plain deleted paragraph per
cell. Insertion requires exactly one U+200D in the first cell's insertion, at
its end, and empty remaining cells or one plain insertion per remaining cell.
U+200D stays in the text. Cell revisions must share attribution. Other structural
row histories require loss permission and retain supported cell text history.

A plain middle-item deletion in a top-level body list keeps the original editable
numbering for decimal labels followed by a period. The saved list history must
contain the removed and empty join paragraphs with matching list and paragraph
styles. The change point starts the next plain item. An explicit historical
restart requires loss permission because Word can review the numbering change
separately from deletion. A contiguous suffix of plain, same-style items
preserves the historical sequence up to the next ordinary explicit restart
or the list end. One backward explicit continuation can extend the suffix
through a second ordinary root list with the same list and paragraph styles.
The historical suffix uses a separate native numbering definition so the
restored item and its successors retain one editable counter after rejection.
Unqualified suffixes keep editable deleted text with the surviving list's
numbering. Nested lists, overlapping changes, continuations with unresolved
history, and incompatible change points require loss permission.

Character-format changes with a prior text style use native run-property
revisions within one ordinary paragraph. Reject restores prior run properties.
One source change can produce separately editable run and paragraph-mark revisions.

`text:track-changes` controls future recording and defaults to true in a
tracked-change declaration. Revision markup defaults to shown. See
[`ShowRedlineChanges`](#editing-view-and-saved-state). An empty
`RedlineProtectionKey` leaves tracking unlocked. A nonempty key requires loss
permission to keep recording enabled and omit the lock.

Ranges must balance within a story. Marks with no scoped declaration are ignored.
Crossing repeats, overlapping paragraph-mark attribution, empty deletion bodies,
unattached changes, unsupported formatting history, comments on changes, tracking
inside comments or other page-story content, mixed or overlapping histories and other
structural changes require diagnosed fallback. Deleted bookmark, note and
variable bindings are omitted with a warning.

## Fields, properties and indexes

Fields retain authored caches, request recalculation when live and lock when fixed.
Invalid flags or typed values, and markup in character-only fields, fail.

| Source field | Native mapping and limits |
| --- | --- |
| Page number/count | `PAGE`/`NUMPAGES` with numbering switches. Adjacent or adjusted pages use diagnosed caches. |
| Bookmark/note reference | `REF`/`PAGEREF`/`NOTEREF` for text, citation, page or direction, including forward targets. Missing targets and unsupported formats use diagnosed caches. |
| Date/time | `DATE`/`TIME` with scoped Gregorian pictures, language and color. Caches are independent of optional typed XML values. |
| Metadata | Built-ins or `DOCPROPERTY`. Fixed/live state and caches are independent of optional `meta.xml`. [Document properties](properties.md) |
| Simple string variable | Main-body `SET` assigns string literals. Display/getter `REF` binds to the last preceding assignment. |
| Static string user variable | `docVars` and `DOCVARIABLE`, with cross-story getters. |
| Basic sequence | `SEQ` maps basic ODF/OpenOffice increment, repeat and nonnegative reset expressions with Arabic, Roman or Latin numbering. Named value, page and direction use bookmarks and `REF`/`PAGEREF`. |

Page and reference fields work in the body, spans, links, lists, cells, secondary stories and
notes. Repeated identities resolve to the first copy with a warning. Temporal pictures cover
two- or four-digit years, numeric/textual months, days, weekdays, hours, minutes, seconds and
AM/PM. Picture literals and field arguments escape separately. Adjustments, alternate
calendars, elapsed/fractional seconds, automatic ordering, conditional styles and apostrophes
in literals use caches.

Caches cover computed, numeric or temporal variables, chapter-dependent sequences,
caption/chapter projections, interactive input, and getters outside the body or before
assignment. Updates outside the main body or in omitted structures invalidate definitions.
Missing or duplicate declarations and type conflicts fail. Hidden setters and case-safe aliases
bind independently of caches. Editing a `SET` updates its `REF` fields. Inserting a setter
preserves existing bindings.

Document-wide TOCs select headings, named paragraph styles or both. Heading fields retain outline
bounds, applied outlines and hyperlinks. Style fields include automatic and contextual variants.
Comma-separated names and levels must fit Word's 255-character argument. Regeneration uses
Word's list separator. Mixed selection uses the applied native styles' outline levels, which
must match source heading levels within the selected depth. Headings selected by both rules
use their outline level. Disabled style selectors have no effect.

Style classes, ambiguous names, `Normal` (which includes unstyled paragraphs), secondary-story
styles and levels beyond the contents depth or Word's nine-level limit need loss permission.
So do marks, chapter scope, margin-relative entry tabs, other index families, nested indexes,
indexes in secondary stories or cells, and non-paragraph caches.

Templates apply only to levels selected by headings or named styles. They support linked text,
dotted right-edge page numbers and one contiguous range of levels without page numbers. Matching
outlined styles support decimal chapter numbers followed by a space. Generated styles share
Word's TOC level names and inherit compatible source formatting. They copy custom tab formatting
so Word supplies the right-edge tab. A first saved entry with custom stops needs a single dotted
right tab for page-number regeneration. Conflicting level styles and other recipes need loss
permission.
Unsaved Writer `Contents` styles use `Index` inheritance and 5 mm indent steps. An unsaved
`Index Link` style gives a plain link. Declared styles retain authored formatting.

TOC titles stay outside the field. Nonempty creation titles need loss permission. Unlocked, clean
TOC fields preserve saved text, tabs, formatting, links, nested fields and stale entries. Nested
live fields also start clean. Empty caches use a one-twip carrier. Unsupported generation leaves
supported caches as ordinary content. Index protection follows section protection.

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
