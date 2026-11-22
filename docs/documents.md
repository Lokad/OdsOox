# Text-document conversion: ODT → DOCX

Call `TextDocumentConverter.ConvertAsync` with `TextDocumentConversionOptions`, a host budget,
diagnostic sink and cancellation token; see the shared [stream, failure and ownership contract](memory.md).
Inputs use ODF 1.2/1.3/1.4 ZIP32 packages with matching mimetype/manifest identities, safe XML
and checked paths/CRCs. Encryption and ZIP64 fail. All three versions share this feature profile.
Empty document script/event registries are accepted; script code, event bindings and unknown
registry content require diagnosed omission. No scripts are executed.

## Document settings

Optional `settings.xml` preserves these policies from OpenOffice's expanded view/configuration
sets. Policies that need document-level switches share one linked native DOCX settings part:

| Source setting | Native behavior |
| --- | --- |
| `InBrowseMode` | Web or print view |
| `ShowRedlineChanges` | Show or hide insertion/deletion and formatting markup; retain history and comment visibility |
| `LoadReadonly` | `true` recommends opening read-only. `false` uses ordinary editable opening. |
| `ProtectForm` | Retain form-protection mode while keeping unprotected sections editable |
| `ProtectBookmarks`, `ProtectFields` | `false` uses native editing defaults. `true` requires loss permission. |
| `EmbedFonts` | Retain the font-embedding policy for a future editor save |
| `EmbedSystemFonts` | Include or exclude common system fonts independently of the embedding switch |
| `AddExternalLeading` | External font leading, through the inverse `noLeading` switch |
| `MsWordUlTrailSpace` | Underline trailing spaces |
| `MsWordCompTrailingBlanks` | `true` uses native Word trailing-space alignment and underlining; `false` requires loss permission |
| `DoNotJustifyLinesWithManualBreak` | Suppress justification of lines ending in a manual break |
| `AdjustTableLineHeightsToGridHeight` | Adjust table line heights to the document grid |
| `BalanceSpacesAndIdeographicSpaces` | Balance half/full-width spaces |
| `AddParaTableSpacing` | Word adds adjoining paragraph margins with `true` and takes the larger margin with `false` or when omitted. |
| `AddParaTableSpacingAtStart` | `true` uses Word’s default before-spacing behavior at supported page, column, and story starts. `false` requires loss permission. |
| `AddParaSpacingToTableCells`, `AddParaLineSpacingToTableCells` | `true` uses native paragraph and line spacing at the bottom of table cells. `false` requires loss permission. |
| `UseFormerLineSpacing` | `false` uses native proportional spacing between paragraphs. `true` requires loss permission. |
| `PropLineSpacingShrinksFirstLine` | `true` lets reduced proportional spacing shrink the first line. `false` requires loss permission. |
| `GutterAtTop` | Place declared page gutters at the top; omitted widths stay zero |
| `PrinterIndependentLayout` | `disabled` uses printer metrics; `high-resolution` uses device-independent layout |
| `TabsRelativeToIndent` | Legacy custom-tab origin when no ODF paragraph-default origin is declared |
| `AlignTabStopPosition` | `true` uses native Word tab layout in centered and right-aligned paragraphs. `false` requires loss permission. |
| `IsKernAsianPunctuation` | Permit punctuation kerning when run kerning is enabled |
| `CharacterCompressionType` | 0: none; 1: punctuation; 2: punctuation and Japanese Kana |
| `CollapseEmptyCellPara` | `true` uses native collapsing of empty trailing cell paragraphs immediately after nested content; `false` requires loss permission |
| `RsidRoot`, `Rsid` | Retain the original and saved revision-session IDs in the document table |

Flags are Boolean. `PrinterIndependentLayout` is a string, `CharacterCompressionType` is a
short, and revision-session IDs use signed 32-bit storage with unsigned identity bits. XML
whitespace is accepted. Missing settings add no policy. Duplicate or malformed settings fail.
Zero IDs and session counters that precede the root in unsigned order require loss permission.
Writer-specific run and paragraph session markers still require loss permission.
A Writer view area with all four signed 64-bit coordinates set to zero uses the native default.
Nonzero or incomplete rectangles require loss permission.
Empty `PrinterName` and `PrinterSetup`, enabled `AllowPrintJobCancel`, and disabled
`PrinterPaperFromSetup` and `PrintPaperFromSetup` use the native defaults. This also
covers an empty `PrintFaxName`, enabled `PrintTables`, `PrintLeftPages` and `PrintRightPages`,
and disabled `PrintReversed`, `PrintProspect` and `PrintProspectRTL`. Other values require
loss permission.
Writer's empty database names and command and command type zero are defaults. Nonempty names or
commands and nonzero command types require loss permission. Database fields retain their cached
display with loss permission.
`SaveGlobalDocumentLinks` is inactive in ordinary ODT documents. The deprecated `text:global`
flag requires loss permission when enabled. ODF master-document packages are outside the ODT
profile.
See [editor save settings](properties.md#editor-save-settings) for user attribution and versions.
Word-compatible trailing blanks use native defaults; `wrapTrailSpaces` changes line breaking
and cannot preserve Writer-specific trailing-space alignment and underlining.

`PrinterIndependentLayout="low-resolution"` retains device-independent layout with loss permission
for the virtual-printer resolution. `UseOldPrinterMetrics` remains unsupported. Form mode is
independent of read-only advice and change recording/display; protected body sections require
form enforcement, so explicitly disabling it needs loss permission. `FieldAutoUpdate` is unmapped:
DOCX's refresh-on-open switch cannot retain Writer's automatic editing policy.

Embedding settings govern editor saves independently of the [preserved font assets](#text-styles-and-navigation).
`EmbedOnlyUsedFonts` and the three script-selection settings are unsupported; font selection is
not glyph subsetting. Font eligibility/system classification depend on the editor and permissions.
Punctuation permission leaves disabled kerning disabled. Compression is independent of kerning;
pinned Writer ignores both native typography settings, so nonzero compression can render differently.

## Text, styles and navigation

Ruby above the base uses separate editable runs and retains alignment and character formatting.
Below-base placement requires loss permission and moves the guide above the base to avoid
overlap. For complex bases such as links, fields and nested ruby, loss permission retains the
base as ordinary inline content and omits the guide.

Two-line text (`lines`) keeps one editable group across adjacent formatted runs. Word supports
unbracketed groups and matched `()`, `[]`, `<>` and `{}`. The group uses Word compatibility
mode 14 or later and falls back to the Latin face when an East Asian face is unspecified.
Loss permission omits other brackets. Word displays unbroken Latin words and numbers on one
reduced line, which also requires loss permission.

Kumimoji (`letters`) combines the first five supported fullwidth characters in a cell and
keeps later characters at ordinary size. Han, kana, Bopomofo and fullwidth Latin letters and
digits are supported at a uniform size. Unmapped glyphs, interfering tracking or positioning,
and markup that interrupts the prefix require loss permission and keep the ordinary text.

Ordered paragraphs, authored empties, Unicode and nested spans survive. Raw XML whitespace
collapses under ODF paragraph rules; explicit spaces, tabs and breaks remain significant.
DOCX uses native text/tabs/breaks, without SpreadsheetML escape spelling.

Text-property `text:display` retains `none`, visible `true` resets and `condition` with
`text:condition="none"` through style inheritance. Hidden characters remain stored and editable;
consumer view and print settings can reveal them. Field/section display controls remain separate.

Text `fo:font-variant` retains `normal`/`small-caps`, inheritance and explicit resets without
rewriting stored characters. `fo:text-transform` retains `uppercase` as editable Word All Caps
and `none` clears an inherited transformation. The uppercase mapping covers ordinary Latin,
Greek, Cyrillic, Armenian and fullwidth letters, including Turkish dotted I. Cases outside the
qualified display, such as sharp S, Georgian, alphabetic ligatures and accented lowercase Greek
in Greek-language runs, require diagnosed loss. Lowercase, capitalization and active transforms
combined with small caps also require loss permission. Lossy conversion retains original text and
any independent small-caps formatting. Word and pinned Writer retain native small caps and
formatting edits, though their ODT imports misread some declarations and resets.
`SmallCapsPercentage66=false` uses Word's normal 80% small caps with native font-size rounding.
The 66% setting requires loss permission.

Text `style:text-emphasize` retains Asian-only filled circles above/below, hollow circles above,
accents above and explicit `none` resets. Script selection follows the ODF ranges; Latin and
complex text remain unmarked. Calligraphic dots, hollow circles/accents below and mixed-script
numbering labels with active emphasis require diagnosed loss. Word and pinned Writer render
the native marks; clearing edits survive. Fonts/languages affect mark size and placement.
Their ODT imports differ, and Writer drops added DISK marks on DOCX save.

Text and paragraph `fo:background-color` retain solid RGB colors and explicit `transparent`
resets through defaults, named parents, automatic styles and nested spans. Their layers remain
separate from table-cell shading. Headers, notes and numbering labels use the same text mapping.
Background images and `draw:fill` styles require diagnosed loss; an omitted paragraph image leaves
its declared solid color. Pinned Writer can ignore an automatic paragraph's transparent reset over
a colored parent; the equivalent common-style reset renders correctly. Native retention does not
certify universal editor behavior.

Text `loext:opacity` (legacy `draw:opacity`) retains 0–100% in increments of 0.001%, with inheritance
and explicit resets. Documents declaring opacity use Word 2010 text-fill extensions and native
compatibility mode 14, which Word needs to apply the fills. Other readers can ignore the effect.
LibreOffice's automatic-color `0%` sentinel remains opaque automatic text; explicit RGB `0%` keeps
invisible text stored. Opacity-only character styles bind their foreground at actual use sites;
their unbound native definitions cannot retain an editable color-dependent fill. Numbering labels
need a bound foreground. Word can freeze automatic fills on reexport or reset transparency on a
color edit; future editing and cross-reader rendering remain qualified limits.

Embossing, engraving, and outline apply to editable runs, including inherited effects and resets.
Joint relief and outline require loss permission and keep the relief. An outline with opacity
uses a stroke carrying that opacity. Relief with opacity requires loss permission and keeps the
opacity and any outline. Text `fo:text-shadow` retains one editable shadow with signed physical
offsets, optional blur and sRGB color. Omitted color uses the resolved foreground. `none` clears an
inherited shadow. Shadow and outline can share a run. A shadow combined with relief requires loss
permission and keeps relief unless opacity already takes precedence. Lossy conversion keeps the
first shadow in a stack, uses an authored sRGB fallback for ICC colors and uses fixed black when
the shadow would follow automatic foreground. Font-relative or device-dependent offsets and
system colors require diagnosed omission. Pinned Writer uses a preset shadow for active values.

Paragraph/character styles resolve named parents within their family; automatic styles keep
their declaring-part scope. Body/notes use content.xml automatic styles, headers/footers use
styles.xml. Missing references, duplicates and inheritance cycles fail. Font aliases resolve in the declaring
part, then styles.xml; styles.xml never borrows content-local declarations.
Named paragraph `next-style-name` links map to native next-paragraph styles, including forward
references, self-links and cycles. A named child without a link continues with itself. Automatic
paragraphs use their common parent's link; explicit links on automatic/nonparagraph styles require
loss permission. These links preserve editing intent without certifying every editor's behavior.
Native paragraph styles link to their named parents. Inherited top and bottom margins follow
the parent, with explicit named-style resets and local automatic overrides. Other paragraph
properties and character formatting retain resolved values. Font-face declarations and direct
Latin/East Asian/complex family properties retain roman, swiss, modern, script and decorative hints
and fixed/variable pitch in a linked font table. Direct hints require a face on the same property
element; hints without one are ignored. Aliases and direct names that agree case-insensitively
merge complementary hints in their source scope. Conflicting hints retain the first native value
with loss permission; differing alias/direct names require diagnosed alias retention.
System-family selection remains unsupported.
Stored hints do not certify identical font substitution or editor rendering.

Package font sources retain static TrueType and CFF OpenType bytes in native regular, bold,
italic and bold-italic slots. Source family aliases survive; an omitted family comes from the font
data. Style-linking flags and Unicode/symbol character maps also come from the file; explicit
source style descriptors must agree. Native parts use the original bytes and a zero font key.
SFNT table bounds/checksums and ZIP integrity are checked without loading fonts or decoding glyphs.
Unused font files stay in the package without active bindings; identical alternatives share a
binding. Competing assets retain both files and require diagnosed loss of their selection policy.
Variable/CFF2 fonts, collections, web-font containers, unsupported source descriptors and fonts without a Unicode family
or Unicode/symbol map require diagnosed omission. The converter neither subsets nor repairs fonts;
original permissions and any existing subset remain unchanged. Editor resaves can rewrite font data.

| Formatting | Supported subset |
| --- | --- |
| Runs | Latin/East Asian/complex font families or aliases, 1–1638 pt sizes, bold/italic and resets, RGB/automatic color, underline, single and double strikethrough |
| Run placement | Superscript/subscript, percentage offsets, relative heights and baseline resets |
| Paragraphs | Horizontal LTR/RTL direction, alignment, spacing, indents, mixed-script autospace, keep controls and paired widow/orphan limits |
| Tabs | Left/center/right stops, explicit dot alignment with Latin `en-US`, native leaders and global default interval |
| Lengths | pt, in, cm, mm, pc, rounded to half-points/twips |

Underlines retain fixed RGB or `font-color`, single solid, dotted, dash, long dash, dot-dash,
dot-dot-dash and wave patterns in automatic or bold weight, and solid or wavy double lines.
An ordinary single solid underline can skip interword spaces. Other whitespace, weight and
double-line combinations require diagnosed loss and retain the supported parts of the underline.
Numeric and other named thicknesses require loss permission and use automatic sizing.
Fixed underline colors are applied to the converted runs and labels. Named Word styles retain
the line pattern and weight, keeping font-color resets stable across Word saves.

Strikethrough retains single and double solid lines, automatic weight, font color and continuous
spacing. In documents with double strikethrough, the converter applies the resolved line to
each run and label so inherited styles can switch or clear it. Patterns, separate colors,
explicit widths, word-only lining and glyph substitutions require diagnosed loss. Lossy
conversion keeps the text and its native solid line count.

Automatic hyphenation supports paragraph-style `fo:hyphenate`, inheritance and explicit resets in
all text stories. Unselected paragraphs remain disabled when another style enables it.
`fo:hyphenation-ladder-count` retains `no-limit` or positive counts through 65,535 lines.
`loext:hyphenation-no-caps` independently prevents or allows hyphenating all-capital words.
`loext:hyphenation-zone` retains `no-limit` (zero) or 1–31,680 twips of permitted line-end whitespace.
Enabled paragraphs without a zone declaration retain native zero instead of DOCX's absent-value
default of 360 twips. Word stores these policies per document: used declarations and enabled
source paragraphs must agree.
Conflicts require loss permission and omit only the affected policy. An enabled paragraph without
declarations requires no consecutive-line limit and permits capital-word hyphenation. Unused styles
and generated paragraphs do not select document policies; per-style settings have no
independent native storage. Character, table and list-label policies, character-count limits
and other hyphenation controls require loss permission. Readers choose break positions using their
language dictionaries; stored text is retained.
Word substitutes its 360-twip default for stored zero and drops that value on reexport. Positive
zones work in modes 12/14; mode 15 ignores them. These consumer limits remain separate from the
retained native measurements and paragraph masks.

`fo:hyphenation-keep="auto"` permits boundary hyphenation; `page` keeps a word on one page when
selected body layouts have one column. `loext:hyphenation-keep-type="column"` also covers columns.
Standard keeping moves the word; `loext:hyphenation-keep-line="false"` instead moves one whole
hyphenated line, which can leave an earlier consecutive hyphen split across the boundary.
Explicit `true` restores word movement. Used policies must agree document-wide. Keeping requires
Word mode 15 and conflicts with positive zones, disabled external leading, or enabled
page-start spacing. Lossy conversion reports the conflict and retains those layout policies.
Page-only keeping with multiple
columns, other regions and per-style native storage remain unsupported. Writer treats standard
page-only keeping as column keeping and defaults to whole-line movement; these differences remain.

Line numbering supports left decimal labels, intervals 1–100, offsets up to 22 inches, continuous
or per-page restarts, and a named character style. Paragraph inclusion inherits with explicit resets.
Missing intervals use 1; missing offsets use native automatic spacing. Active paragraph-local
restarts, other margins/formats, skipping empty lines, counting text boxes, separators and colliding
native role names require loss permission. Disabled numbering keeps no inactive parameters.
`text:line-number` is ignored unless the same property group enables numbering. Empty paragraphs
at section changes can still count differently. No pagination is calculated.

Custom tab sets inherit as a whole; a child set replaces its parent, including an empty reset.
Stops use physical positions, translated from the paragraph's leading indent by default. The
ODF 1.4 paragraph-default `text:relative-tab-stop-position` can select the outer margin instead;
a conflicting legacy setting requires loss permission and retains the ODF declaration. The
default paragraph `style:tab-stop-distance` maps to the native global interval. These default
attributes on ordinary styles are ignored as ODF specifies; a cell-family default interval
requires diagnosed loss.

Character alignment is qualified for `.` with explicit `en-US`. Word decimal tabs use the
[host's regional separator](https://support.microsoft.com/en-gb/word/use-decimal-tabs-to-line-up-numbers-with-decimal-points);
DOCX's [decimalSymbol](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.wordprocessing.decimalsymbol)
controls field evaluation. Other delimiters require loss permission.
Dot, hyphen, underscore and middle-dot textual leaders override line style. Single solid/dotted/
dash lines map to native leaders; other patterns, double lines and independent leader color/width
require diagnosed loss. An active tab with a declared
zero interval or an indent-relative automatic grid out of phase with the native grid also requires
loss permission. The converter preserves explicit stops and the stored interval in those cases;
it does not synthesize a page-wide automatic grid or promise editing-time indent propagation.

Paragraph `text-autospace` retains `none`/`ideograph-alpha` inheritance and resets through both
native letter/number boundary flags. Pinned Writer import ignores native off requests;
the retained flags do not establish universal rendered spacing.

Paragraph `style:line-break` (`normal`/`strict`) and `style:punctuation-wrap`
(`simple`/`hanging`) inherit independently and map to native `kinsoku`/`overflowPunct` flags.
Explicit resets survive. Forbidden-character sets and eligible hanging punctuation depend on the
reader and text language; conversion supplies no custom character list. Pinned Writer import
ignores native line-break off requests and reverses hanging-punctuation flags, so stored policy
retention does not certify identical wrapping in that reader.

Text language metadata maps Latin, East Asian and complex-script slots independently to native
`w:lang`. Language/script/country components inherit per property; full RFC language tags take
precedence over legacy components, including inherited ones. Parsing checks lexical forms, without
consulting a platform locale or language registry. Active country/script metadata without a language
code or full tag requires diagnosed omission; shared numbering labels need a complete locale.
Writer's paired `none` language and country values on the default graphic style require loss
permission and fall back to inherited language when no script code or full tag is supplied.
This retains metadata without certifying proofing, shaping or identical editor language selection.

Font selections inherit independently through paragraphs, spans, cells, notes, stories and list
labels. Native `rFonts` retains Latin names in both ASCII/high-ANSI slots, plus East Asian and complex
slots. This records selections without certifying identical glyph assignment or substitution.
Complex-script size, normal/bold weight and normal/italic slant inherit and reset independently
of Latin formatting, using native `szCs`, `bCs` and `iCs`. East Asian metrics use separate runs and
character styles because DOCX shares their size/weight/slant properties with Latin text. Selection
follows [ODF 1.4 §20.358, table 23](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-style_script-type):
unmapped scalars inherit the preceding script within the paragraph, initially Latin. This preserves
current text metrics; inactive script properties and future script-dependent typing behavior can
differ. Mixed Latin/East Asian native list labels or custom note marks with differing metrics need
diagnosed loss; lossy mode retains Latin metrics. Explicit script-type overrides remain unsupported.
Named common paragraph, text and cell styles resolve percentage sizes and physical size offsets
against their named parent, then their family default (12 pt when absent), independently per script.
Fractional sizes survive inheritance; native output rounds once to half-points within 1–1638 pt.
Relative sizes in automatic/default styles or list-level properties require diagnosed loss, as do
concurrent size and nonzero offset attributes; lossy mode retains the size attribute. A zero offset
with an explicit common-style size is supported. Native styles retain resolved values, not editable
relative expressions.
Numeric weights 400/700 mean normal/bold in all three channels. Invalid enum values fail. Other
numeric weights, oblique faces and fallback font lists require diagnosed loss; a fallback list
retains its first family in lossy mode.

Pair kerning (`style:letter-kerning`) and physical letter spacing (`fo:letter-spacing`) inherit
independently across text styles and spans; `normal` resets added spacing to zero. Spacing rounds
to twips within ±22 inches; pixel lengths require diagnosed loss. Kerning maps to a native size
threshold that preserves on/off across the supported 1–1638 pt range. This flattens the Boolean
policy rather than promising arbitrary future font-size edits. Pinned Writer treats every nonzero
native kerning threshold as enabled, so off retention does not establish identical rendering there.

`style:text-position` inherits as one position/height group. Bare `super`/`sub` uses native automatic
alignment and reader-chosen height. Numeric positions use the current script's unscaled font height;
an omitted height chooses 58% for nonzero placement, 100% at baseline. With an explicit height and
automatic direction, conversion chooses a 33% rise or 8% drop. Offsets and scaled sizes round once
to half-points, within ±22 inches and 1–1638 pt respectively. Invalid groups fail; unrepresentable
offsets/heights fail with `FormatLimit`.

Relative character-style placement is compiled at each use, where the actual font is known.
Unbound style definitions cannot retain an editable relative placement expression. Selected script
runs preserve their current metrics; inactive script properties and future edits can differ.
Size-dependent numbering placement without a bound font, or different offsets within one mixed-script
label, needs diagnosed loss. Automatic placement, custom heights and reader-dependent font metrics
do not certify identical rendered baselines across applications.
Absent source values use Liberation Serif 12 pt, black, ordinary text and zero paragraph spacing.
Font availability, shaping, line breaking and pagination belong to the reader.

`style:use-window-font-color="true"` selects native automatic text color; `false` restores the
separately inherited `fo:color`, with black as the unbound default. Changing RGB alone leaves an
inherited automatic selector active. This applies to spans, paragraphs, cells, notes, stories and
labels. Light/dark thresholds and the actual window foreground depend on the reader/system.
Pinned Writer can discard a dormant parent RGB or treat a child RGB as disabling automatic color;
equivalent explicit source controls retain the intended colors.

Horizontal paragraph writing modes `lr-tb`/`lr` and `rl-tb`/`rl` map to native paragraph direction.
Inheritance and explicit resets survive. `page` resets to the containing layout's LTR direction
within the supported page/section/cell profile; it does not inherit a parent paragraph's RTL value.
Physical left/right alignment stays physical, while start/end follow direction. Vertical/sideways
writing, automatic editing-time direction and RTL layout objects remain diagnosed exclusions.
This does not impose a direction on each character run or certify general BiDi/editor parity.

Widow/orphan limits inherit independently, with an implicit two-line default. A pair of two-line
limits enables native widow control; both limits at zero or one disable it. Counts above two and
one-sided constraints require diagnosed loss. Mixed limits retain inherited native behavior in
lossy mode; arbitrary independent counts have no single DOCX flag.

Contextual spacing ignores adjoining margins only when both paragraphs enable it and share a common
paragraph style. Automatic styles compare by their named parent. In Word, each enabled group has
its own spacing identity and inherits its named style or document defaults. Local margin overrides,
explicit resets and automatic run and paragraph-mark formatting take precedence. Conditional styles
remain unsupported, and general pagination remains unqualified.

Line height inherits as one property across normal, proportional, fixed and minimum modes.
`style:font-independent-line-spacing="false"` uses native font metrics. Font-independent spacing
requires loss permission. A local `fo:line-height` overrides minimum height and extra leading.
Percentages round to 1/240 of a native
line; fixed/minimum physical heights round to twips. Values must fit positive native units;
nonpositive or rounded-zero heights fail with `FormatLimit`. Pixel lengths, extra leading alone
and concurrent minimum/extra declarations require diagnosed loss. Proportional metrics and
baselines depend on the editor. Writer clamps percentages below 50% in the tested layout,
while Word can lay out lines at the requested smaller percentage.

Run hyperlinks retain text, formatting, tabs/breaks, target boundaries, tooltip/frame metadata
and supported on-request/new/replace behavior. Equal external destinations share relationships;
occurrences stay distinct. URI/IRI spelling survives; relative links escaping the source package
map lexically to the target package base. No destination is opened.

Point/range bookmarks preserve positions, including forward links and overlapping/cross-paragraph
ranges. Safe ASCII names up to 40 characters remain; other/empty/colliding names receive deterministic
unique names and internal remapping. External deep links must use the converted name. Self-links
use a synthetic document-start bookmark without an extra paragraph. Duplicate/unbalanced identities
fail. Ranges cannot cross body/header/footer/note story boundaries.

Unmapped package-member/object/heading fragments, element-level XML-ID/RDF semantics, named anchors, automatic
activation and separate visited styles require loss permission. Lossy mode keeps label text and
supported formatting. Tooltip/frame bounds are 260/255 characters; excess is diagnosed and omitted.

## Lists, headings and tables

Lists use native numbering through nine levels, with headers, multiple item paragraphs, nesting,
style starts, item restarts and discontinuous continuation. The first direct paragraph gets the
label; headers/later paragraphs do not advance it. Sublists-only items retain their implicit
ancestor counters without inventing parent paragraphs. Explicit continuation references precede
the Boolean continuation flag.
Styles use named/automatic scopes, inherited levels, declaring-part font aliases and implicit
paragraph-style hints discovered before output.

Supported labels are decimal, repeated Latin letters (a…z, aa, bb…), Roman, suppressed labels
and Unicode bullets. Modern label alignment maps margins, indents, tabs, separators and fonts;
legacy positioning supports zero minimum label distance. Counter overflow/nesting bounds fail.
Authored list tabs can extend past the hanging indent. Other tabbed levels keep a fallback at
the text indent. An empty label omits its separator and list tab unless Writer's
`NoNumberingShowFollowBy` is enabled. Visible custom labels keep their separators.
Word compatibility mode 15 requires loss permission when it would replace a later authored
list tab with the hanging-indent stop.

Named `number:num-list-format` templates retain literal text and reordered/repeated level
placeholders in ordinary lists and outlines. `style:num-list-format-name` overrides legacy
prefix/suffix/display-level attributes. Definitions resolve in their declaring part, then common
styles. References above the current level are ignored; suppressed number formats contribute no
number. A literal-only template can still display a label. Numeric placeholders for bullet levels
and literal percent-digit sequences require diagnosed loss; DOCX has no escape for the latter.

Producer `loext:num-list-format` strings use exact `%1%`…`%9%` markers and override legacy affixes
and display-level attributes. A suppressed current counter displays the producer's inferred outer
affixes; a suppressed ancestor also removes following literal text up to the next percent sign.
Unlike named templates, unavailable level markers remain literal and need loss permission.
Trailing suppressed references, concurrent named/inline formats and inline formats on bullet
levels require diagnosed loss. Lossy conflicts retain the named format or authored bullet.
The pinned producer can loop on a trailing suppressed reference; conversion rejects it strictly.

Word can lose a repeated current-level placeholder on save/reopen after renumbering native levels.
Pinned Writer can export invalid numbering overrides. Both source importers ignore named ODF
formats in the observed controls. Current native rendering and save/reopen behavior remain separate.

A restart/style/context change can create a native instance. Unavailable ancestor labels become
bound text while the current counter stays live; editing earlier lists cannot update that bound
text automatically. Affixed/supplementary-plane bullets use constant numbered templates, preserving
the visible label with a different editor classification. Image labels, synchronized letters
(a…z, aa, ab…), cross-level consecutive counters, per-item overrides, numbered-paragraph markup,
relative bullet sizing other than 100%, percent affixes and legacy distance require diagnosed
fallback. Text survives; unsupported labels/counter behavior can change or disappear.

Headings share the paragraph/list path and preserve actual outline levels 1–9 without invented
formatting. The document outline style controls labels/layout; heading style overrides share its
counters. Missing ancestors consume initial values; higher headings reset lower counters and
suppression does not advance them. Enabled restarts use an explicit start or zero when absent;
an inactive start does not restart. Headings in ordinary lists use the list counters independently.
Paragraph default-outline metadata
is retained, while existing ordinary paragraphs explicitly suppress inherited outline assignment.
Outline definitions above level nine require diagnosed omission in lossy mode; active headings
above nine still fail rather than being lowered or dropped. Heading IDs/conditional styles and
broader reference behavior remain unsupported.

Tables preserve declared grids up to 63 columns, ordered rows/cells, rectangular horizontal/vertical
merges, repetition, nested paragraphs/lists/tables and required final cell paragraphs. Overlaps,
missing covered placeholders, out-of-grid/past-end merges fail. Repeated cells must be unmerged;
repeated rows cannot contain vertical merges/continuations. Missing trailing ordinary cells become
empty cells. Repeated XML identities need loss permission: only the first copy keeps each identity.

Table/row/column/cell properties resolve per property through explicit cell parents, row default,
column default and family default. Explicit resets stop fallback. Cell text precedes paragraph/span
formatting. Supported properties include physical widths, weighted columns against an absolute
table width, alignment/indent, row height/minimum/splitting, initial repeating headers, fills,
padding, basic borders and vertical alignment. Table names become captions; distinct native table
styles identify adjacent tables. Row/column/cell style identities and parent editing graphs
are flattened. Row sizing inherits independently of splitting and other row properties. The
nearest fixed or minimum declaration selects the height. Optimal sizing grows with content and
retains any inherited minimum. Word's stored height limit is 31,680 twips, and fixed heights must
round to at least one twip. Explicit collapsing borders choose the wider shared edge independently
of native border-style weights. Each active table retains at most two converted rows to resolve adjacent edges;
native cell border ownership can differ from the source declarations. Merged boundaries without
a qualified uniform native assignment, and separating borders, require loss permission.
Priority comparisons use exact decimal lengths before native rounding; excessive source precision
fails rather than choosing a different winning style or color.
Double borders divide the source total width equally between two strokes and their gap. Native
components round to eighth-points within 0.25–12 pt; out-of-range values require loss permission.
Custom component ratios remain unsupported. Editors can apply further width rounding.
Typed table behavior/formulas, covered-cell content/styling, noncontiguous headers,
relative weights without total width and other effects require loss permission; covered text is
never silently discarded.

## Pictures, pages and stories

Manifest PNG/JPEG/SVG assets retain original bytes, including recognized unreferenced members.
Package IRIs resolve escapes and ordinary dot segments. Container checks validate headers,
lengths, PNG CRCs/end markers, without decoding pixels or certifying compressed scans.
SVG checks require well-formed XML and an SVG root; DTDs are prohibited. Rendering and resource
resolution are outside conversion. The first supported frame alternative wins. Preferred SVG uses
the Office 2019+ SVG binding, with the first later PNG/JPEG as compatibility data if supplied.
SVG-only has no fabricated raster fallback; older consumers may not display it.

Inline and paragraph/character/page-relative pictures retain fixed dimensions, supported reference
areas/alignment/offsets, square/top-bottom/run-through wrap, distances, order and foreground/background.
Names/title/description, inherited mirrors and whole-picture hyperlinks survive. Repeated placements
get distinct IDs. First-physical-page frames before body blocks attach to the first paragraph;
a leading table/picture-only body needs a one-twip carrier. Other standalone/later-page frames
require pagination support and are unsupported.
Inline image and text baseline shifts compose under the same ±22-inch compatibility bound.
Image opacity supports 0–100% in increments of 0.001%, with inherited values and explicit opaque
resets. It multiplies existing pixel alpha through a native effect; media bytes and geometry survive.
Inherited raster crop rectangles and `fo:clip="auto"` resets stay editable. For PNG/JPEG with
explicit physical density and no EXIF metadata, signed insets round to 0.001% of the original
image independently of frame size. The encoded image survives. Crops with no visible original
area fail. SVG, missing physical density and EXIF metadata require loss permission to omit the crop.
Fixed-size pictures with physical page offsets and run-through wrapping retain ordered translations
and editable rotations. Other picture anchors, group members, scaling and shear require loss
permission to omit the transform.
Picture `draw:shadow` styles preserve inherited visibility, RGB, opacity and signed page offsets,
independently of image opacity and mirrors, in body text, repeated cells and supported stories.
Visible shadows need a resolved color and both offsets; hidden shadows retain no inactive effect.
Native offsets round to EMUs and 1/60000 degree and remain physical after resizing. Inline flow
reserves geometric shadow extents; transparent-pixel and antialiasing bounds can differ by editor.
Zero image/shadow opacity adds no shadow extent. Blur and `style:shadow` remain unmapped.

Other media/base64/external sources, image text, frame objects, other effects, conditional
mirrors and dynamic wrap are unsupported. Missing dimensions need diagnosed intrinsic-size/aspect
fallback using PNG/JFIF density or 96 dpi; SVG-only frames require explicit dimensions or are
diagnosed and omitted. EXIF orientation/color management and layout equivalence
are unqualified. Missing package members and malformed containers fail.

Rectangles, circular rounded corners, full circles and ellipses, and straight lines remain editable
in Word 2010 and later. Nested groups retain member order, geometry, names, alternative text and
embedded pictures. Shapes share picture anchors and wrapping. Labels retain editable paragraphs,
supported styles, spans, links, spaces, tabs and line breaks. Solid fills and strokes, opacity,
line width, and supported shadows and text insets survive.

Empty or collapsed groups, independent child anchors, group style effects, transformed shapes
and other contours require loss permission.

Editable text frames support fixed width, fixed or content-sized height, and inline or floating
placement. Frame stories retain supported paragraphs, lists, tables and hyperlinks. Solid
backgrounds, uniform solid borders and padding survive. Fixed frames can be group members.
Positive minimum heights become initial extents in lossy mode. Editors can resize below that extent.
Named floating frames with fixed dimensions can share an editable chain within the body or within
one header or footer. Continuations may contain an empty paragraph as a placeholder. Unmapped
chains retain their frame stories independently in lossy mode. Repeated frames retain a link on
the first expanded copy. Height caps, variable widths and nested text boxes require loss permission.

Page sections map dimensions, margins, orientation, vertical alignment and supported page
counter formats. An explicit default page layout supplies default properties. Writer's built-in
`Standard` master supplies the initial page layout and header/footer variants when present.
The last definition with that effective name applies. A nonempty `style:display-name` takes
precedence over `style:name` for this selection. Paragraph/table master assignments start pages,
even for the same master, and an assignment on the first block takes precedence. Assignments
inside cells are ignored as ODF requires. Restarts occur only at page starts. Inherited auto clears
break/restart controls. Ordinary paragraph page breaks keep the current section. Master assignments,
geometry changes, page-number resets and table boundaries retain section handling.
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

Automatic different-master changes, side-only pages, backgrounds/borders, column separators,
outer indents, unbalanced columns and conditional/hidden/linked section behavior require
loss permission. Cached section text survives; external sections are never fetched. Cell column/
page changes and incompatible boundary combinations require loss. Negative margins become zero with
warnings; invalid/cyclic/missing references and unrepresentable geometry remain errors.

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
On single-column pages with multicolumn sections, Writer's `FootnoteInColumnToPageEnd`
places existing footnotes across the page. The DOCX uses a single footnote column in
each section and Word compatibility mode 15. Loss permission is required when the
document also has multicolumn pages, positive hyphenation zones, disabled external
leading or enabled page-start spacing.
Section/chapter configuration, note masters, affixes, synchronized letters and continuation notices
need diagnosed fallback; nested notes and notes in headers/footers are unsupported.

Complete page-layout footnote separators retain solid/disabled paint, RGB color, thickness,
alignment, before/after spacing and body-relative width from 0 to 100% in 0.1% increments.
The native rule also applies to continued notes and survives without existing note bodies.
The first selected body layout chooses this document-wide policy; differing selected policies
require diagnosed loss. Patterned lines, incomplete declarations and finer/out-of-range percentages
need fallback. Zero maximum footnote-area height means unbounded; finite caps are unsupported.
Word retains the rule through save/reopen and dimension edits; its renderer draws a minimum
hairline at zero width. LibreOffice misimports these native special-story rules. Whole-page
rendering and insertion-style parity remain unqualified.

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
supported spans, links, fields and PNG/JPEG/SVG pictures use the ordinary content writer. Each deletion
body is retained once under admission and replayed for its occurrences. Attribution uses the
[comment metadata limits](#comments), without invented authors or timezones.

One source change can produce several native records for runs and paragraph marks; editing them
individually does not preserve the source change as one atomic operation. The authored
`text:track-changes` flag controls future edits, independently of existing history; its ODF default
is true. Change marks without declarations in their enclosing text scope are ignored under ODF rules.
Editors may add their required caret paragraph when the entire current story is empty.
Writer's empty `RedlineProtectionKey` uses the native default of unlocked change tracking.
A nonempty key enables recording even when `text:track-changes` is absent or false. Strict
conversion rejects the key. Lossy conversion keeps recording enabled and warns that the lock was omitted.

`ShowRedlineChanges` in view settings preserves markup visibility separately from recording edits.
Hiding changes keeps their text and attribution available for later accept/reject operations;
it does not hide comments. An absent source setting leaves the native shown default.

Formatting history, comments on changes, tracking in comments/header/footer scopes, nested or
overlapping insertion/deletion history, structural table/list/section history, heading/layout history
and distinct historical paragraph formats require diagnosed fallback. Deleted bookmark, note and
variable bindings require omission. Ranges must balance within an independent story; ranges crossing
repeats, overlapping paragraph-mark attributions and empty/unattached definitions require fallback.

## Fields, properties and indexes

Fields retain caches independently of live instructions. The converter reads no clock, reconciles
no stale display and evaluates no fields. Live fields request reader recalculation; fixed fields
keep native locks where mapped. Literal cached characters stream without invented values.
Malformed flags/typed values or nested element content in character-only fields fail.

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
applied-outline selection and hyperlinks. Titles stay outside; saved entries keep exact text,
tabs, formatting, links, nested fields and stale caches. Fields start unlocked and not dirty;
conversion generates no entries. Empty saved bodies need one explicit one-twip field carrier.
Marks/additional styles/chapter scope, entry templates, disabled heading selection and other
regeneration settings require loss permission; supported saved content survives without a
misleading generation instruction. Other index families, nested/story/cell indexes and non-paragraph
caches are outside generation support. Index protection uses the section-protection policy.

## Loss policy and working set

Strict mode fails on unsupported parts/elements/attributes/style values. `AllowLossy` warns and
omits the diagnosed feature. **Unknown blocks and inline elements can lose their entire subtree,
including cached text.** Known character-only author/sender, file/template/sheet/chapter,
page-continuation and database fields instead retain literal caches with loss warnings and no
misleading live instruction. Their caches preserve exact characters and surrounding formatting;
nested markup and invalid fixed flags still fail. Do not use lossy mode when arbitrary text
retention is required.
Formatting history, equations, embedded objects, user-context/database fields and general computed
dataflow remain unsupported. Safe rejection does not establish feature support.

The shared [memory contract](memory.md#what-the-library-admits) describes admitted working sets,
streaming paragraphs/stories and repeated-table storage.

See [delivery checks](qualification.md), [reference policy](conversion-baseline.md) and the source
checkout’s fixture evidence at `tests/fixtures/features/README.md`. Native schema/content checks do not
establish universal editor behavior, reference package equality or pixel parity.
