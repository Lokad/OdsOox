# Feature reference findings

These observations concern the pinned Windows LibreOffice 26.8.2.2 studies, not universal behavior
of office applications or fresh qualification of the current build. Original ODF sources and
independent expectations remain authoritative.
The fixture [index](README.md) describes current intent and commands.

## Spreadsheet observations

| Area | Recorded reference differences and evidence limits |
| --- | --- |
| Numbers | The explicit currency glyph and ISO unit differ from the reference label; maximum decimals, scientific notation and quoted literals also differ. Native stored values/units remain separate from display evidence. |
| Diagonal borders | Native fixed directions and real direction edits survive in Excel and Calc. Source inheritance, row/column defaults, valid whitespace and medium-line import differ. Conditional paint is one native group: partial flags can erase or recolor another line. Complete converter groups retain policy; Calc renders the qualified native rules. Excel's `DisplayFormat` reports them correctly, but its PDF export can retain fixed diagonals. Calc resaves an explicit black outer edge as automatic color. Source conditional row defaults and geometry also differ. Base-format edits do not rebind compiled groups; no universal editing or pixel parity follows. |
| Formulas | The reference changes a Boolean cache type, computes an absent cache and represents forced recalculation differently. A repeated-formula probe imports only the first occurrence; the native path repeats all authored formulas/caches. |
| Primitive shapes | Native labels retain authored run formatting; source graphic/paragraph style imports can disagree. Closed native extents differ by 0.01 mm in Calc's API. Physical rounded-corner guides retain their radius after resizing in Excel; Calc misinterprets the guide's units and flattens it on resave. Stored geometry, actual editor observations and raw PDFs remain separate evidence. |
| Circles | Excel ignores original center/radius attributes but reads the converted bounds. Bounding-box equivalents have identical Excel shape vectors and label placement before/after resizing; cell-font rendering and shape-type identities differ. Calc changes some sizes by 0.01 mm, enforces a minimum zero-object size and drops negative native anchors. Editor resizing can clamp negative positions. |
| Drawing extents | SDK 3.5.1 applies an Excel-specific Int32 limit to drawing extents. Published-XSD drawing parts and actual Excel reads/saves accept larger values, retaining their exact XML. The raw SDK failures remain; API dimensions have Single precision. This does not establish large-object rendering behavior. |
| Paths | Converted cubic/quadratic/smooth contours match independent native controls in Excel before/after resizing. A missing post-close restart can make a compound contour invisible despite readable nodes. Calc rebases source contours and changes bounds/anchors on export. Same/reversed closed boundaries retain interior holes in source/native Calc renders; page positions still differ. Native viewport dimensions use a separate 32-bit range; exact integer reduction preserves larger source coordinate systems. |
| Duration formulas | Calc wraps `TIME` to a clock and rejects negative totals, contrary to ODF's unbounded duration definition. Native arithmetic retains duration fields; Excel agrees with independent numeric, text, logical and error intent. Calc imports native empty text as blank. Repeated source cells/rows are lost or shifted. |
| Clock hours | Native Excel HOUR rounds fractional seconds and rejects negative serials. QUOTIENT avoids its approximate INT floor; explicit ISO fields avoid losing clock precision in whole-day subtraction. Converted original/edited results agree in Excel. Calc changes close-boundary values, empty text and error identity, accepts different text extensions and fails nested LET bindings. Raw source imports and editor saves remain separate evidence. |
| Clock minutes/seconds | MINUTE selects ODF's shared rounded-second rule, rather than its conflicting floor alternative; SECOND wraps to 0–59. Converted values and operand edits agree in Excel. Its ROUND and comparisons can move a value below a half tie upward; exact doubling with integer quotients avoids this. Calc retains approximate-quotient, empty-text, error and nested-LET differences. |
| Gregorian DATE | Excel agrees with 147 original/edited typed calculations and 13 name, nesting, repeat and year-window controls. Calc's native import treats empty text as blank, changes literal #REF! inside LET to #NAME?, and fails nested LET. Its source imports differ on two-digit years in the main fixture while isolated default/declared-window controls agree; optional out-of-domain argument behavior also differs. Native Gregorian serials and unchanged caches have independent intents; no universal editor or visual parity follows. |
| Matching | Excel requires array context for typed criteria masks and rejects a computed scalar MATCH vector; native single-cell array bindings and conditional one-cell selection retain exact results. The original and edited targets agree with independent typed intent in Excel. Calc can treat logical scalars as both numeric and logical; the native predicate combines those tests as a Boolean. Calc displays some selected logical results as numeric 1 and imports explicit empty text as blank. Those reference differences remain. |
| Hyperlinks | Numeric/formula links, titles and some rich linked text are omitted. Fragment/relative URI spellings also differ; representation changes require resolved-target checks before being called loss. |
| Printing | Inherited master/default margins and automatic first-page behavior differ. Custom paper attributes pass the published XSD but fail SDK checks and are ignored by Excel; loss permission remains required. |
| Manual page breaks | Native positions and bounded add/clear edits survive in both editors; fitting can suppress them in print. Calc resaves vertical scope at row 65,536; Excel's cell-based add operation creates partial breaks limited to the print area. Source named styles, after-breaks and horizontal-break imports differ. Excel consumes the declared manual prefix; an absent/zero `manualBreakCount` loses breaks, while the optional total count is redundant. Excel retains 1,024 breaks on either axis; 1,025 prevents opening. SDK count bounds are lower (1,022 rows / 1,023 columns), contrary to the published XSD count type and observed Excel behavior. |
| Views | Export retains only the last source view; native import/reexport retains the first native view and drops future preview zoom. Single-view controls recover active/frozen/scroll state, not universal UI fidelity. |
| Configuration | Source and actual target imports retain five document display flags and automatic/manual calculation. Manual operand edits retain cache 99 until explicit calculation yields 18; automatic edits yield 18. On initial automatic import the source recalculates to 14 while the target retains 99, despite its full-recalculation requests. This establishes edit-policy behavior, not load-cache or Excel UI parity. |
| RDF inventory | DOCX reexport of the actual target retains all five source statements and live bindings under renamed custom-XML parts. XLSX reexport drops the data parts and leaves a dangling relationship, failing validation. Source exports contain no linked source-inventory store. These outcomes do not establish general editor or visual parity. |
| Printed stories | Named rich-span formatting, area/gap reservation and native reexport margins/scaling differ. A renderer prints an escape prefix despite valid retained ST_Xstring spelling. |
| Pictures | The reference cannot import a valid percent-escaped-space member IRI. A compatible source variant changes that IRI, not output normalization. Native reexport rewrites names/alternative metadata, rounds geometry and rewrites resources. |
| Notes | Source export loses an inline annotation. Native reexport changes empty authors/boxes and emits duplicate VML identities. Stored note boxes and comment-at-end printing disagree with rendered sizes/pages. |
| Literal validation | Primary/reference retries and a no-validation control time out without output. This does not establish a validation-specific defect; reference equality and interactive behavior remain unavailable. |
| Temporal validation | Compact date/time rules agree in 352 source/native invalid-data audits after numeric, text and calculated edits. The source importer drops spaced comparison operators; compact equivalents produce identical converter bytes. These are pinned Calc audits, without interactive entry enforcement or Excel UI evidence. |
| Reference bounds | Source/native cell-bound edits, relative callers and scoped lookup agree. Changing a named constant leaves stale validation thresholds even after recalculation, while a fresh formula sees the new value. Vector-name intersections agree; out-of-area/rectangle criteria behave as zero bounds instead of scalar errors. These common reference discrepancies remain separate from retained names/geometry and do not establish Excel entry behavior. |
| Expression bounds | Hidden Calc invalid-data trials agree for native arithmetic/function bounds, caller axes, repeated bindings, local/global name lookup and operand edits. Source `TIME` bounds retain the duration disagreement above. These checks do not establish Excel entry behavior or general array/error coercion. |
| Filters | Export uses native tables but loses selections/numeric bounds, changes wildcard/nonempty criteria and drops a hidden-button filter. Table representation itself can preserve named areas. Native and reference-generated import controls both time out. |
| Conditional styles | Export loses default-bound rules, rounds a threshold and changes number/border formatting. Bounded-print renders differ despite independently checked native rule/base state. |
| Automatic text color | Source import loses inherited dormant RGB on explicit disable, lets a child RGB change override inherited automatic color, and drops a nested span's text. Explicit equivalent controls agree with native selectors. The page control has identical glyphs/fonts but wider native cell fills; full-page pixels differ. Both formats print automatic text black even on the dark cell, including after background edits. Adaptive printing and Excel behavior remain unqualified. |
| Script fonts | Three explicit text controls have identical glyphs, embedded fonts and unmasked 96 dpi pixels. Unspecified script metrics use different application defaults; an explicit fallback control produces identical native bytes. Source import drops nested span text. Numeric-picture painting uses the Latin font/fallback despite stored Asian properties; explicit-font, conditional and formula controls retain positioning differences. Direct left-alignment controls have no observed source effect. These disagreements remain separate from native font bindings; formula-result profiles require diagnosed Latin fallback. |
| Alignment selectors | Schema-valid source controls disagree with the specified fixed/value-type rule on import. Six actual native targets retain 123 observed alignment properties over initial import, recalculation and an operand edit. All 18 source/native glyph and unmasked pixel comparisons differ; no visual equality is claimed. Formula value-type alignment requires diagnosed native-general fallback; fixed booleans/errors use explicit right alignment. |
| Literal lists | Reference export truncates a long choice, drops its following entry and changes dropdown state/caches. Its x12ac extension preserves punctuation choices in a dedicated audit; the base fallback splits a comma-containing item. The general reader’s unresolved extension alone is not proof of lost choices. |
| Relative names | Native forced recalculation agrees with authored results. Source boundary cases return zero instead of an invalid reference; export replaces some negative-relative definitions with #REF! and changes caches. Equivalent sheet-local copies are not themselves loss; some relative A1 forms exceed the bounded reader grammar. |
| Live validation sources | Export changes base-sheet lookup, dropdown suppression, message whitespace, some relative definitions, stored empties and caches. Controlled UNO validity/edit trials agree across source/native cases; these are in-memory audits, not Excel dropdown/entry UI evidence. Two-dimensional list UI remains consumer-specific. |

The early-1900 numeric/calendar discontinuity affects native formula/validation dependencies even
when coordinates and source-scalar records are correct. The converter explicitly rejects workbooks
combining early typed dates with used value predicates or cell formulas until dependency translation
exists. Prompt-only and unused rules do not trigger that guard. Conditional temporal picture changes
also require diagnosed loss; fixed-format scalar checks cannot be bypassed.

## Text-document observations

Word and pinned Writer render native emphasis on Asian text, preserve unmarked Latin runs and
retain stored characters through clearing edits. Filled circles above/below, hollow circles above
and accents above survive native saves. Writer reports native dots as DOT, rather than its source
DISK enum; adding its DISK property renders correctly but loses marks on DOCX save.
Mark sizes and page spacing differ. Original ODT imports misapply marks to Latin,
lose disc marks or miss inheritance. Clearing emphasis reproduces the corresponding unmarked
page within each editor; this does not establish source/target or cross-editor pixel equality.

Word and pinned Writer retain native small caps, normal resets and unchanged stored case through
real formatting edits. Equivalent resolved declarations match native glyphs, fonts and unmasked
pixels within each editor; removing small caps visibly changes the page. ODT import misreads
some variant/reset declarations, including valid whitespace spellings. Writer also loses small
caps with a concurrent inactive text transform. Raw exports retain text and pass SDK validation;
source-derived formatting discrepancies remain. These controls do not establish general typography
or cross-editor pixel equality.

Pinned Writer reads producer inline list formats and their suppressed-counter affixes; Word's ODT
import uses legacy fallback labels. A trailing suppressed reference loops in the pinned renderer;
the isolated failed run retains its timeout and owned-tree cleanup. Initial implicit ancestors are
needed even without printed parent paragraphs. Writer can ignore an authored unprinted restart;
conversion retains that declared value. Appending a paragraph to an unstyled source heading can
lose its outline role, separately from the retained native heading counter.
The source importer also gives those unstyled headings 18-point bold text; native conversion
retains the declared 11-point paragraph default. The observed labels/text agree without pixel parity.

Word and pinned Writer ignore ODF 1.4 named list-label formats and fall back to legacy labels.
Converter-native templates retain reordered/repeated counters, literal labels and outlines in both
editors, including an appended heading. Word resaves can renumber a level but rewrite only the first
current-level placeholder; actual reopen loses the repeated value. Writer exports can duplicate
level overrides and use SDK-invalid justification. Original text survives these observed exports;
package validity, current rendering and save/reopen label retention remain separate results.

Text opacity uses Word's text-fill extension and compatibility mode 14; Word's implicit mode 12
ignores the fill despite schema validity. Word stores its alpha as transparency, opposite the
specification prose's opacity description. Pinned Writer retains declared transparency but paints
the source opaque in the probe; partially transparent automatic-color imports can become fixed
white. Word's automatic placeholder preserves initial contrast, but reexport can freeze its color
and a subsequent color edit resets transparency. These remain separate from stored text, color
selection and declared-opacity intent.

Word and Writer ignore the fixed `text:display="condition" text:condition="none"` form on ODT
import. Native hidden text retains characters, nested resets and real visibility edits in both
editors. Word can export source-derived visible child styles as false over hidden parents; standard
toggle checks and Word's own display then disagree. Converter-generated targets retain explicit
run states and agree with independent checks and Word readback.

Fraction pictures retain numeric values and source units separately. Source importers can collapse
number-style scope or misread valid signed/zero-padded attributes; Excel also changes optional
fraction padding. Calc can ignore large variable limits. Excel can show hashes for large improper
numerators even with ample width. Raw editor resaves can respell or round numeric caches. Excel
retains the converter's original scalar records in the controls; Calc and direct ODS exports omit
them. These outcomes remain distinct from native picture retention and rendered quantities.

Consecutive-hyphen limits and capital-word permissions have different scopes: ODT declares
paragraph policies, while Word stores document policies. The converter retains uniform used values
and diagnoses each conflict independently. Actual Word keeps native policies and applies edits;
its ODT importer discards the finite limits and capital-word restriction in the controls. Pinned
Writer reads those source policies but ignores the native settings. These import differences remain
separate from stored case, paragraph masks and rendered breaks. Adding only a capital-word policy
to a child text-property group can also make Writer drop inherited automatic hyphenation.

The producer's integer hyphenation zone is in twips. Word applies positive native zones in modes
12/14, but ignores them in mode 15. Stored zero instead reads as Word's 360-twip default and is
dropped on reexport; the automation API rejects zero as an edit. The converter retains native zero
without substituting a nonzero value or inferring visual equality from that declaration.

Line-number controls retain native interval/distance/restart properties and inherited inclusion.
Ordinary page breaks preserve the preceding empty line through a paragraph break. Seven controls
match glyphs/pixels, including bold/italic body defaults with normal number fonts; an appended
line also matches. Header variants match pixels across four pages, with raw glyph differences.
Font bytes can differ despite matching pixels. Writer applies an otherwise ignored paragraph
start value and displays 2 instead of the declared page reset 7. Real section-ending empty lines
remain unqualified. Its empty native character-style getter does not describe actual number
painting; rendered font/color and role-name/inheritance mutations qualify that binding.

Automatic text color preserves a selector separately from its inherited RGB value. Pinned Writer
source import can discard that dormant RGB when a child disables the selector, or interpret a new
RGB as disabling an inherited selector. Equivalent explicit sources recover the intended colors and
produce byte-identical native output. Light/dark and fixed-color controls match unmasked pixels.
Actual cell-background edits retain black/white adaptive text and fixed red, with exact source/target
glyphs and pixels. Legacy paragraph-background setters can report a changed value while paint stays
unchanged; they cannot alone qualify an edit. Leading-table source controls also retain a 0.7874-inch
margin where the target uses the authored one-inch first master; an explicit initial page assignment
aligns those controls. The original margin and color differences remain separate.

Text/paragraph background controls retain exact fonts, glyphs and unmasked pixels for solid colors,
inheritance, common-style resets and the mixed five-page fixture, including transparent text over a
colored cell. An automatic paragraph's transparent reset instead retains the parent's paint in the
source import; the equivalent common-style reset agrees. Legacy paragraph-color API readback reports
transparent even while the PDF paints a fill, so it cannot qualify paragraph backgrounds. Native
solid foreground shading can equal clear background shading. A colored `nil` can still paint in the
reference and remains outside the oracle for transparent resets; resets without a color are qualified.
Raw PDF drawing operations differ in some controls whose pixels match. No normalization or general
Word editor/visual parity follows.

| Area | Recorded reference differences and evidence limits |
| --- | --- |
| Text languages | Source/actual-target character portions agree on complete Latin/East Asian/complex language tags, including script and variant tags. A country-only character style imports with an empty Latin locale, even when a character parent supplies the language; the explicit language/country control agrees. The converter resolves components by [ODF property inheritance](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#element-style_style). Raw differences remain; proofing and rendered layout are unqualified. |
| Embedded viewport | Source objects retain the aligned/nonuniform windows and snap a partial-cell crop. Twelve source/actual-target embedded-object trials keep both sheets and all original values. The tested native embedding path reverts the window to its default despite valid `oleSize` metadata; native column metrics also differ. Independent live range/first-view bindings pass separately. Undeclared dimensions are not inferred from family defaults. No embedded rendering or Excel editor parity is claimed. |
| Workbook file sharing | Source and actual-target read-only states agree for all four recommendation/password combinations. Edit Document accepts the correct public fixture password and keeps a wrong-password attempt read-only. Native recommendation loads ask a question that source loads do not. Re-export substitutes `_MarkAsFinal` for the recommendation, omits the legacy verifier with an unnamed reference profile, resets automatic calculation and replaces cache 99 with 14. These raw differences remain; no Excel editor or visual parity is claimed. |
| Spreadsheet protection | Password-free protection and explicit cell flags import correctly; the reference export uses the same sheet restrictions. Source import and export lose the row-default lock/formula-hiding flags on two repeated blank cells with a conflicting column default. The converter retains row precedence required by [ODF §19.619](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html#attribute-table_default-cell-style-name). Password-free unprotection succeeds. Command-state queries agree but do not prove editor enforcement; no Excel editing or visual parity is claimed. |
| Font hints | XLSX import retains all five families. DOCX portions can ignore stored family/pitch, including direct script hints; the reference's own export also loses bindings. Source import applies some alias hints that ODF says to ignore and resolves conflicting names differently across controls. Matching source names accept complementary hints; conflicting native bindings remain diagnosed. Raw glyph/pixel differences remain; no substitution or visual parity follows. |
| Script font selections | Three native selections and nested restoration agree with local-declaration and literal controls. Source import ignores a complex-slot alias declared only in styles.xml; conflicting alias/literal selections follow XML attribute order. The converter uses common declarations and direct named-face selection under [ODF §§16.1/16.23](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html). Both attribute orders produce identical library targets. Raw differences remain; four requested font files are hash-pinned. Glyph assignment, substitution and rendering remain unqualified. |
| Complex formatting | Source/actual-target character properties agree on Latin and complex-script size, weight and posture across seven runs, including nested normal resets. Numeric 400/700 controls agree and produce identical converter output. Requested regular/bold-italic font files are hash-pinned. These property checks do not establish glyph selection, layout or visual parity. |
| East Asian formatting | Source/actual-target imports agree on the active script's size, weight and posture, including nested resets, supplementary CJK and numeric 400/700 aliases. Native run splitting changes inactive Latin/East Asian properties; raw differences remain and future typing behavior is unqualified. Weak-scalar selection is the converter's documented policy. No shaping, glyph substitution or visual equality follows from character-property observations. |
| Relative font sizes | Simple percentage/offset and nested-reset controls agree on active metrics. When named-parent sizes differ from family defaults, the source import uses the defaults in these controls. Chained percentages and an offset after a percentage also disagree. The converter applies each operation to its resolved parent under [ODF §§20.190/20.284–288](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-fo_font-size), then rounds to native half-points. Equivalent explicit-size sources give identical converter output. Aligned-default controls isolate fractional rounding from parent-resolution differences. Raw disagreements remain; editable relative expressions and visual parity are unqualified. |
| Widow/orphan control | Six two-page controls have identical unmasked 96 dpi source/target rasters with the pinned Windows renderer, including first-line and last-line page boundaries. Limits of one allow the same splits as zero, while native properties report zero. A source child without local properties resets inherited disabled limits to two; an explicit equivalent agrees with the target and gives identical converter bytes. The converter retains ODF parent inheritance and diagnoses independent or larger limits. Other fonts, renderers and editors remain unqualified. |
| Contextual spacing | Four one-page common/automatic-style, different-style and disabled controls have identical unmasked 96 dpi source/target rasters. In a mixed true/false pair the source import removes one margin; the target retains both, following [ODF §20.255](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#attribute-style_contextual-spacing)'s requirement that both paragraphs enable suppression. Native style groups retain common-parent identity while separating enabled and disabled paragraphs. Raw mixed-state render differences remain. Other paragraph-spacing models and future editor behavior are unqualified. |
| Line height | Ten one-page plain/mixed-size Arial controls agree on imported modes/heights, all three line baselines and exact unmasked 96 dpi rasters for normal, 115%/150%, fixed and minimum heights. Source import resets an empty common child of a fixed-height style to normal; the native target retains its inherited height. An explicit equivalent source agrees and produces identical converter bytes. Local primary declarations override secondary minimum/extra values under [ODF §20.204](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/part3-schema/OpenDocument-v1.4-os-part3-schema.html#property-fo_line-height). Extra leading differs from proportional spacing in both plain and mixed-size probes and remains diagnosed. These observations do not qualify general font metrics, clipping, tall objects, pagination or future editor behavior. |
| Paragraph direction | Horizontal paragraph direction preserves physical versus logical alignment. Eight mixed Hebrew/Latin controls and one page-reset control have identical source/target glyph positions and unmasked 96 dpi rasters. Initial physical-left/right RTL outputs placed text on opposite sides; those failures are retained. Source import resets an empty common child to LTR; the native target retains inherited RTL. An explicit equivalent agrees and yields identical target bytes. Source `page` remains an unresolved enum in import properties, versus resolved native LTR; its containing-layout behavior is checked separately. Other layouts/scripts, general shaping and future editor behavior remain unqualified. |
| Document settings | Source/actual-target imports agree on read-only recommendation and four compatibility flags for both polarities. Omitting two false switches avoids the reference enabling them merely on element presence; explicit-false failures remain recorded. The reference ignores native web-view selection while retaining the source web view. These are import/property checks, without Word UI or layout parity. |
| Form mode | Native imports retain mode and section exemptions; text stays editable before/after clearing the mode. Writer can resave the previous mode after its property is cleared. Word's ODT import drops mode and changes latent section flags. Region protection follows the section policy. |
| Protected regions | Word/Writer enforce the tested main-flow, nested, terminal and adjacent ranges and independent unlocking. Word's ODT import loses locks and adds paragraphs. Writer's imported TOC container can make protected cached entries editable; native Word retains their intended lock. Nested source regions become native section fragments. |
| Lists/headings | Sublist/continuation counters, affixed bullets, repeated-letter overflow and inferred list styles differ. Some repeated headings disappear; default-outline assignment can override actual heading numbering. Duplicate native numbering overrides prevent a complete reference label-intent result. |
| Tables/cascade | Export loses repeated list text/inferred labels and changes cell fallback. Captions and extra paragraphs differ. The renderer can join adjacent distinct native tables and stretch their grids; adding a paragraph fixes that probe but changes source content and is not library output. |
| Navigation | Export drops link occurrences/tooltips and expands an empty clickable extent onto adjacent text. Bookmark/fragment spelling differences are distinct from confirmed destination/extent loss. |
| Pictures | Percent-escaped member IRIs fail import; a separate plain-name variant still loses one repeated picture. Geometry/resource rewrites and duplicate fallback drawing identities remain separate findings. |
| Image opacity | Both importers ignore source default/parent opacity in the controls. Explicit mirrored Writer pictures appear on its drawing surface rather than in its text-graphic collection. Pinned Writer ignores the inline native alpha multiplier: primary and opaque native rasters agree. Calc applies it, with integral percentage rounding on import. Original PNG alpha and media bytes survive; source/native page parity is not established. |
| Pages/stories | Page counts can agree while geometry, section/header selection, numbering, links and text layout differ. Carrier paragraphs are explicit native structure, never ordinary authored empty paragraphs. |
| Mirrored margins | Five original source/native controls agree in glyphs, fonts and 96 dpi pixels. Writer ignores standard ODF gutter widths, causing different absolute gutter-edit results; native widths survive. Mirroring and native top gutters are mutually exclusive: the diagnosed lossy fallback retains physical margins. General editing parity remains unqualified. |
| Notes | Source import/export shifts configured starts and loses an endnote table/cell. Native output keeps starts and content; citation, separator and endnote pagination differ. |
| Footnote separators | Word retains native rules, continuation rules and dormant policy through save/reopen and insertion. Primary/tight-page line bounds agree with source Writer within 0.15pt; zero width renders a minimum 0.1pt hairline. Word resaves drop neutral paragraph shading under colored body defaults; raw intent rejections remain. Writer ignores inherited source defaults and misimports native rules. Whole-page parity is unqualified. |
| Boundary hyphenation | Word applies keeping in mode 15; mode 14 ignores it, while mode 15 ignores positive zones. Standard keeping moves the word. Explicit whole-line movement can leave a preceding consecutive hyphen split across the boundary. Writer treats standard page-only policy as column keeping and chooses whole-line movement by default. Published RNG rejects the vendor attributes; bounded extension-profile checks are separate. |
| Page/reference fields | The renderer ignores an authored fixed cache; export also drops its lock. Repeated-letter formats differ. Duplicate note-reference ranges can be unclosed/empty despite passing SDK checks. |
| Date/time fields | Source import mis-scopes a header picture into body/notes. Native rendering reparses locked French/ambiguous caches and mishandles some literal escapes; XML still retains caches, locks, language and instructions. Live timestamps vary with render time. |
| Metadata | Source/reference loses a custom-date field display and mis-scopes a modification picture. Native properties/field caches remain distinct; keyword separators and page/text appearance differ. |
| Automatic field updates | Writer's `FieldAutoUpdate` controls variable/reference refresh after edits. The pinned DOCX importer behaves identically for false/true/absent `updateFields`; explicit refresh updates stale results. Title/user fields can update independently. These policies are not interchangeable. |
| Variables | Native rendering truncates quoted/backslash SET literals; plain Unicode controls work. Complete instructions/values/caches remain in XML. Source rendering also misses a header sequence target. |
| Tables of contents | Reference selectors/cache content can retain intent, but named index/title identities are lost. A native-to-ODF parser recovers outline bounds; this is not Word regeneration evidence. Source rendering times out, so visual comparison is unavailable. |

The table-cascade export times out but leaves an inspectable DOCX. That file fails inherited
font/cell/text/name intent and has an SDK alignment finding; its presence does not turn the failed
run into a pass. No completed repeat is established for that study.

## Schema and fidelity interpretation

Autospace controls retain both native boundary flags. Writer import ignores off requests in three
equivalent Boolean spellings; the off glyph/raster mismatch remains. An explicit-layout on control
has exact glyph origins/fonts/sizes and unmasked 96 dpi pixels. Empty source child styles reset to
on; an explicit inherited-value equivalent restores off on source import and produces identical
converter bytes. These limits do not establish general script shaping or Word editing parity.

Next-paragraph style links survive native import and six actual paragraph-break insertions,
including cycles, self-links, named-child defaults and contextual-spacing identities. Pinned Writer
source import instead resets the authored links to self, even without display names or cycles;
the source/native disagreement remains. This does not establish behavior in other editors.

Layout-setting controls retain printer-dependent/device-independent selection, paragraph/table
spacing, half/full-width space balancing and top-gutter policy on source/native import in both
states. Low-resolution source layout imports as high-resolution device-independent DOCX layout;
conversion requires loss permission for that distinction. These are property checks, without
printer-device or rendered-layout equality claims.

Custom-tab controls retain alignment, leaders, replacement/reset sets and translated positions.
Three explicit-layout equivalents have identical embedded fonts, glyph origins/sizes and unmasked
96 dpi pixels for source/actual converter output, including outer-margin and hanging-indent cases.
Raw source import ignores a default custom stop and the ODF 1.4 origin attribute; equivalent
explicit stops/legacy configuration restore agreement without changing converter bytes. A separate
named-child import also resets inherited stops. Reference export loses comma alignment under en-US,
and an indent-relative automatic grid can shift after the last custom stop. These differences remain
visible; arbitrary delimiters, zero/shifted automatic grids and general editor behavior are unqualified.

East Asian paragraph controls retain strict/normal line-breaking and hanging/simple punctuation
policies. Pinned Writer ignores native `kinsoku` off requests and reverses `overflowPunct`, including
equivalent numeric/word Boolean spellings. The raw mixed-policy and normal-opening glyph/raster
differences remain. A strict opening-punctuation control matches embedded fonts, exact glyphs and
unmasked 96 dpi pixels; it does not qualify hanging punctuation or other readers' character lists.

Character-spacing controls retain native size-threshold kerning and physical added spacing. On,
expanded and contracted controls match embedded fonts, exact glyphs and unmasked 96 dpi pixels.
Pinned Writer enables every nonzero threshold, so off rendering differs. A zero-threshold mutation
renders like source-off in that reader but fails the independent effective-threshold intent;
this comparison artifact is unqualified. Native thresholds preserve both Boolean states throughout
the supported font-size range; general shaping and future font-size edits remain unqualified.

Document typography retains three compression modes and punctuation-kerning permission independently
of run kerning. The native settings agree with ECMA semantics and the pinned Word binary mapping;
Writer's DOCX importer ignores both. Narrow justified controls distinguish all three source layouts.
Both no-compression controls match embedded fonts, exact glyphs and unmasked 96 dpi pixels; nonzero
compression differs. The punctuation toggle has no observed visual effect for this font/text, so
these matches do not qualify its visual effect.

Text-position controls preserve automatic super/subscript and explicit shifts/heights. Nine of eleven
isolated source/actual-target pairs have identical unmasked 96 dpi pixels; four have exact glyph
origins. Numeric placement retains about 0.05 pt coordinate differences. Embedded font programs
partition glyphs differently; raw hashes remain unequal, while actual ASCII glyph outlines/advances
agree. Explicit-height automatic placement uses a converter-chosen baseline; source/target differences
remain. Writer clamps heights above 100% and its export simplifies named custom positions/heights;
the converter instead retains authored explicit sizes. Note cursor properties report inherited
baseline/subscript, while displayed markers can use a separate note style. Writer drops physical
shifts on native note references; cursor readback alone does not prove marker appearance.
These checks do not establish general editor parity.

Note-style controls resolve reference/citation roles and existing body formatting independently.
Writer applies insertion defaults to unstyled existing notes and substitutes built-in 10 pt styles
when that default is removed; explicit paragraph styles retain their declared sizes. Combined
footnote/endnote configurations and native marker display retain import/render differences. A sole
footnote's red reference glyph agrees exactly in text/font/size/color/origin; whole pages differ.
Native properties follow ODF's declared style roles and insertion-only default semantics. Future
insertion associations and overlapping position/style precedence remain unqualified.

ODF 1.4 error scalars expose a standards disagreement: the RNG uses `office:string-value`,
Part 3 table 14 names `office:error`, and OpenFormula §4.6 retains the legacy string description.
The native-error fixture qualifies the explicit RNG encoding. Pinned Calc imports its error
constants as blanks, and the calcext compatibility encoding as text. Actual XLSX imports need
explicit recalculation to expose error values, and lose some saved display caches. Recalculation
recovers six codes but changes the constant `#REF!` to `#NAME?`. The target's unchanged `t="e"`
values and formula caches pass independent native checks; these reference mismatches remain.
Typed text/error operand edits agree across all three imports. No editor/visual parity follows.

Collapsed-table border controls distinguish source width priority from native style weights,
including asymmetric merges, repeats, nesting and resets. Pinned Writer can choose a narrower
double border over a wider dotted border on ODF import, drop repeated source rows, and merge an
adjacent native table pair. Its export loses table captions and rounds narrow double borders;
component checks use separate content anchors without qualifying the failed full intent. Paired
native edge edits preserve the intended line on the isolated three-point double-border control.
Word 16.0.20527.20196 renders equal one-point source/target double strokes, but its three-point
source import rounds differently. Isolated controls retain text and embedded fonts in both
readers; exact glyph positions and unmasked page pixels differ. These observations qualify
neither full round trips nor general visual parity.

Gutter controls retain width, binding edge and physical margins independently. Word requires an
explicit unequal-column count: omitting it can lose a column and add a page while keeping text and
schema validity. Native Word controls with equal physical margins render identically with and
without gutters, including headers. Writer shifts native headers under top gutters and ignores
the standard ODF gutter attribute; its legacy import handles expanded margins but mishandles
the equivalent shorthand. Default-page-layout imports also differ. Native gutter edits retain
width and body margins; subsequent resizing of fixed unequal columns need not preserve source
weight ratios. These component checks do not qualify full source round trips or general editing.

Worksheet column direction remains independent of cell addresses, formulas, merges and text
reading order. Pinned Calc and Excel import explicit table modes but can ignore named table parents
or `page` inheritance; explicit equivalent controls distinguish those import losses from the native
mapping. Native RTL layouts retain saved panes and mirror picture positions without flipping image
payloads. Source/native column metrics, source print pagination and source view retention can differ.
Calc cannot load the complex picture source control (interaction error 264976); the smaller original
picture control loads and exposes its physical positions. Neither native picture import nor matching
column order proves full rendering parity. Standalone Calc exports omit the embedded viewport in
both LTR and RTL controls, leaving embedded rendering unqualified.

Automatic underline thickness grows with the current font, and font-color underlines follow actual
text-color edits. A fixed-color native counterexample matches the original pixels but diverges after
the font color changes. Calc can drop a named source character style; an explicit automatic style
restores the tested appearance. Cell-font edits retain native rich-text overrides, while selected-text
edits change those runs. Full font, raw re-export SDK and source/native raster differences remain
separate from the underline checks; these controls do not establish general editor or rendering parity.

SVG-only and dual SVG/raster native bindings load as vectors in pinned Calc/Writer. Diagnostic
alternatives with visibly different content distinguish active SVG from raster selection; these
are dispatch controls, not equivalent fallbacks. Calc's minimal source import prefers SVG despite
raster-first author order; Writer respects that minimal control, but also changes selection in the
larger source fixture. Both source importers lose repeated drawing occurrences. Native targets
retain the authored selection and all repeats. Original raster/vector payloads, SDK validity and
rendered vector paths are checked separately; general SVG, Excel and pixel parity remain unqualified.

Producer theme palettes retain their names and twelve RGB roles in Calc and Writer, including the
producer's black default for an omitted color value. A palette-only counterexample changes the live
palette while matching the original page pixels; independent palette checks detect that change.
Adding/removing the palette leaves the tested explicit fonts/colors and pixels unchanged. This does
not qualify theme-linked formatting or new-object styling. Reference exports escape literal
`_x0041_` in the theme name as `_x005F_x0041_`; reimport exposes that changed name, although the
native attribute is an ordinary XML string. Full palette checks retain this failure separately
from the correctly retained RGB roles. `loext:theme` is outside the published ODF
grammar. The pinned vendor grammar has an unrelated duplicate-attribute compilation error; unchanged
vendor palette definitions validate the theme subtree separately from a core-only style projection.
Neither component check establishes validity of the complete extended source under published ODF.

The ODF studies use the published RNG grammar/datatypes. Jing -i excludes supplementary DTD ID/IDREF
compatibility checking because the published grammar itself fails that compatibility layer.
Invalid-value controls still fail the grammar/type checks.

Whole SpreadsheetML XSD checks retain known xml:space/simple-ST_Xstring disagreements even when
individual validation/filter/conditional/name components pass. Word reference SDK findings include
logical alignment/Boolean spellings accepted by the base schemas. Validation-only handling of
mc:Ignorable or XML-schema imports is recorded separately; production packages are not rewritten.

The wildcard grid's original and edited values agree in pinned Calc's ODS source and Excel
16.0/build 20527's converter target. Calc cannot evaluate the target REGEXTEST expressions;
active wildcards require a [REGEXTEST-capable consumer](https://support.microsoft.com/en-us/excel/functions/regextest-function).
Saved caches remain authored values until an editor recalculates. This is calculation evidence,
without rendering or package-equality claims.

Writer and Word retain the two declared font-embedding policies in all four combinations and
after independent policy edits. Their raw exports retain the original text and native policy
intent. Font-file inclusion still depends on the consumer and font permissions. Selecting only
used fonts is distinct from selecting only used glyphs; the former is not mapped to saveSubsetFonts.

No study here establishes universal raw/payload/normalized equality, pixel parity or future editor
behavior. Reference repeat payloads can agree while ZIP bytes differ. Forced recalculation,
in-memory validity, parser import/reexport, actual UI interaction and rendering are different
evidence. Reader limitations, timed-out runs and unavailable visuals remain visible outcomes;
none creates a metadata exception.
