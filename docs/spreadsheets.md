# Spreadsheet conversion: ODS → XLSX

Call `SpreadsheetConverter.ConvertAsync` with `SpreadsheetConversionOptions`, a host memory
budget, diagnostic sink and cancellation token. See [README](../README.md#use-the-library)
for usage and the shared [stream, failure and ownership contract](memory.md).

## Packages and values

Inputs declare ODF 1.2/1.3/1.4 and use single-disk ZIP32, UTF-8 part names and stored/deflate
compression. The first entry is the uncompressed ODS mimetype without a local extra field;
it agrees with the manifest. The reader validates identities, paths, local/central headers,
manifest references and consumed-part CRCs. DTDs/external XML resolution are disabled.
Encryption and ZIP64 fail. Output is ZIP32 with at most 65,534 parts and sizes/offsets below
the ZIP64 sentinel. These are format bounds, not processing quotas.

Empty document script/event registries are accepted. Script code, event bindings and unknown
registry content require diagnosed omission; no scripts are executed.

The converter is not a complete source-schema validator. Omitted column declarations are
accepted for compatibility; `tests/fixtures/SOURCE-SCHEMA.md` in the source checkout distinguishes
these inputs from schema-valid variants. Output uses transitional SpreadsheetML/OPC,
deterministic ordering/timestamps and inline strings. Worksheet names are preserved;
unrepresentable names and case-insensitive duplicates fail rather than being renamed.

| Source | Mapping |
| --- | --- |
| Blank / explicit empty string | Remain distinct |
| Strings and Unicode | Inline strings; leading `=` never creates a formula; literal OOXML escapes remain literal |
| Finite numbers | Trimmed lexical value, without a double round trip |
| Booleans | Native booleans, including false |
| Errors | ODF 1.4 explicit `error` scalars and legacy Calc error caches; seven XLSX codes |
| Dates / clock values | Explicit XLSX 1900 date system and native numeric values |
| Fixed nonnegative durations | Numeric days and elapsed formats, including more than 24 hours |
| Percentages / currencies | Original numeric value and supported formats; currency code retains three uppercase letters |
| Repeats / sparse blanks | Compact source records; blank ranges advance coordinates without expansion |
| Merges | Rectangular ranges and covered-cell scalar data; overlap/missing coverage fails |
| Hidden rows/columns | Preserved, including blank hidden rows and compact column ranges |

Limits are 1,048,576 rows, 16,384 columns and 32,767 UTF-16 code units per cell/note text.
Repeat arithmetic is checked before loops. Unknown scalar types and unmapped temporal domains
fail under both policies.

ODF 1.4 `office:value-type="error"` requires a nonempty `office:string-value` in this profile.
Constants and formula caches map `#DIV/0!`, `#NAME?`, `#N/A`, `#NULL!`, `#NUM!`, `#REF!` and
`#VALUE!` to native errors. Identical ordinary strings stay text. For native ODF errors,
unknown codes, display-only errors and the prose-only `office:error` attribute fail under both
policies. ODF 1.4's schema and prose disagree on the payload attribute. Earlier content
versions cannot use the native error type.
Error display captions or rich formatting that cannot survive need diagnosed loss permission.

Paragraph raw tabs/CR/LF become spaces; raw space runs collapse across spans and lose leading/
trailing spaces. Explicit `text:s`, tabs and breaks retain significance; NBSP remains unchanged.
Scalar `office:string-value` preserves its literal value, including CR/LF. Paragraph boundaries,
hard breaks and scalar LF enable native wrapping. An authored no-wrap conflict needs loss
permission; lossy mode enables wrapping with a warning. Fixed row sizes remain fixed and can clip.

### Calendar and number formats

January 1, 1900 maps to 1, February 28 to 59 and March 1 to 61; no February 29 is invented.
Before March 1900, Excel can display the previous weekday and pinned Calc can display the previous day.
Years 1900–9999, unzoned clocks and XML end-of-day `24:00:00` are supported. Nonzero fractional
precision is at most 100 ns. A value that rounds into another calendar day at target precision
fails. Zoned/pre-1900 dates, negative durations and calendar-month/year durations are unmapped.
Fixed durations must be below 2,958,466 days.

Numeric cells with calendar formats support only the common serial interval from March 1, 1900
through year 9999. Early typed dates with numeric/elapsed formats also fail. A workbook combining
pre-March-1900 typed dates with cell formulas or used value-validation predicates fails under
both policies: date-system-aware dependencies are not translated. This conservative guard covers
lists, numeric/date/time and text-length checks; unused rules and prompt-only controls do not trigger it.
Compatible calculation parameters and qualified null-year windows are preserved without loss.
Other epochs, displayed precision, partial-cell matching and iteration
require diagnosed loss; dependent matching formulas are omitted. The application-defined
`AutoCalculate` flag maps separately to the native automatic/manual policy.

Number styles resolve in their declaring part, with common named fallback, inheritance and
defaults. Explicit styles precede typed fallbacks: ISO date/clock, elapsed hours with milliseconds,
two-place percentages, or two-place amounts with literal currency code. Formatting never replaces
the stored number with a rounded display value.

Supported pictures include digit padding/grouping, optional decimals, scientific notation,
quoted literals, Gregorian fields, localized month/day names, clock/elapsed fields, AM/PM,
percentage scaling and text placeholders. Explicit decimal pictures scale by powers of 1,000
without changing the stored value. The maximum base-10 divisor exponent is 128 plus the decimal slots,
with two more for percentages. Other display factors require loss permission.
Engineering exponent intervals from 2 to 30 preserve mantissa padding, including at zero.
Grouped mantissa padding wider than the interval and zero sections beyond the
native format length require loss permission.
`number:embedded-text` inserts literal text before integer digit positions 1 to 30, counted
from the right, in explicit ungrouped decimal pictures. For shorter numbers, the text
appears before the first digit.
A single-space decimal replacement aligns optional digits in explicit decimal pictures.
An empty replacement with only optional digits requires loss permission because Excel keeps
the decimal point on whole values. Other replacement text requires loss permission when used.
Fixed Microsoft locale IDs cover explicit script variants such as
az-Cyrl-AZ and numeric regions such as en-029. Azerbaijani without a script uses Latin.
[Microsoft locale IDs](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-lcid/a9eac961-e77d-41a6-90a5-ce1a8b0cdb9c).
Worksheet formats preserve fr-DZ, sw-TZ and gsw-CH as Excel named locales, with fr-FR,
sw-KE and de-CH as the standard fallbacks. Calc can use its profile locale for sw-KE.
Excel resaves can replace the standard fallback with a locale placeholder. Explicit chart
locale tags require a fixed ID.
`number:rfc-language-tag` takes precedence over the split language, script and country attributes.
Split attributes use two-letter language and country codes with an optional four-letter script.
A lone `en` or `US` selects en-US.
In ja-JP date styles, explicit `gengou` fields preserve short and long Japanese era names and
numeric era years, including padding and mixed Gregorian years.
In zh-TW date styles, explicit `ROC` fields preserve Minguo years and era names, including
mixed Gregorian years. A saved date before 1912 with a Minguo year or era field requires
loss permission because editor displays differ.
Thai date styles support Gregorian and Buddhist fields with Western or Thai digits. Mixing
Buddhist and Gregorian years in one style requires diagnosed fallback to Gregorian years.
In fa-IR date styles, fields that all select `persian` use the Persian calendar. Mixed
calendars require loss permission. Explicit short Persian transliteration preserves Persian
digits in date and numeric pictures. Pinned Calc displays Gregorian dates and uses Western
digits in scientific notation.
Arabic and Hebrew date pictures select the Gregorian calendar. Arabic Gregorian dates and
numeric pictures also support explicit short Arabic-Indic transliteration.
Myanmar (`my-MM`) date, currency and number styles support explicit short Burmese
transliteration. Omitted transliteration uses Western digits. Calc can use a different digit
system or render an ODS currency or fraction picture differently on import.
Other calendar and numeral systems require diagnosed fallback.
Editors use recognized tags for date names. On XLSX import, Calc uses its profile locale for tags including
az-Cyrl-AZ, bs-Cyrl-BA, es-419, es-CU, es-US, fr-029, fr-CD, fr-CM, fr-HT, fr-MA, fr-RE, hr-BA, ru-MD
and both Serbian scripts in BA.
Month and weekday names, digit grouping, separators and AM/PM captions can vary by editor and region.
Omitted decimal precision uses native General, whose display can differ from the source
editor's default. Unmapped locales, automatic ordering, conditional or colored number-style
properties and implicit currency symbols require diagnosed fallback.
Number formats support 30 digit or decimal positions, seven fractional second digits,
255 characters per code and 200 distinct custom codes per workbook. The workbook limit
uses the lower end of Excel's documented range across language versions.
[Excel number formats](https://support.microsoft.com/en-us/excel/get-started/available-number-formats-in-excel)

Fraction number styles retain fixed denominators 1–32,768 or explicit variable maxima 9, 99, 999,
up to 30 all-nine digits. Numerator/denominator alignment, integer padding and grouping remain
independent. Missing `min-integer-digits` selects an improper fraction; explicit zero keeps an
optional whole part. Explicit maxima 1–8, 10–98 and 100–998 use native pictures allowing
denominators through 9, 99 and 999, respectively, with loss permission and a warning.
This fallback requires denominator padding to fit the picture. Unbounded and other maxima and
overwide variable padding require loss permission and use General. Wider fixed-denominator
padding is omitted with a warning.
Pictures round the display without changing numbers, formula caches or source units.
Excel can render spacing and values near zero differently from Calc and has additional
improper-fraction display limits. Other readers can ignore large maxima or source style scope.

Date/time/percentage/currency cells also retain source type/value/unit in an extension:
`extLst/ext` URI `urn:lokad:odsoox:source-scalar:1`, child `scalar` in
`urn:lokad:odsoox:source-data:1`, with original ODF `office:*` attributes. Temporal values use
canonical calendar/ISO-duration spelling. Native display/calculation uses normal floating-point
precision; these exact source records are meaningful content, not disposable metadata.

## Styles and geometry

Font-face declarations and direct Latin/East Asian/complex family properties retain roman, swiss,
modern, script and decorative hints in native fonts, including inherited cell styles and rich runs.
Direct hints require a face on the same property element; hints without one are ignored. Matching
alias/direct names merge complementary hints in their source scope. Conflicting hints or differing
names require loss permission and retain the alias declaration. Changing face clears a prior classification.
System-family selection and pitch have no qualified native mapping and require diagnosed omission;
explicit names survive. Conditional family changes and family hints in header/footer font commands
remain diagnosed exclusions.

Named styles and automatic styles keep their declaring-part scope. Named parents resolve within
their family; cycles/missing references fail. Effective per-property lookup follows cell style
and parents, row default, column default, then family default. Missing values continue lookup;
explicit normal/none resets them. The editing hierarchy is flattened; named cell gallery entries
remain. Blank intersections materialize only when combined formatting differs from native defaults.

| Property group | Supported subset / bounds |
| --- | --- |
| Fonts and rich spans | Latin, East Asian and complex profiles; family/alias, absolute 1–409 pt size, bold/italic; shared underline, strike and RGB/automatic color; family names ≤31 UTF-16 units |
| Cell formatting | Solid RGB/transparent fill, outer/diagonal borders, left/center/right/justify, top/middle/bottom, wrap, shrink and rotations 0–90 or 270–359° |
| Borders | Solid/dotted/dashed/double, native thin/medium/thick width profiles, with a zero width removing the line |
| Style tables | Named styles ≤255 UTF-16 units; at most 65,490 distinct cell formats |
| Physical lengths | pt, pc, in, cm, mm. Row height ≤409 pt and column width ≤255 units for the default cell font |

Border shorthands must supply a width, line style and RGB color. Solid horizontal and vertical
cell borders from 0.255 mm inclusive to 0.275 mm exclusive map to native thin. This interval
has the same effective 15-twip width in Calc as the 0.75 pt control. Other border profiles
use a 0.01 pt conversion tolerance around 0.75, 1.5 and 2.25 pt. Widths outside their profile
require loss permission before quantization.
`style:diagonal-bl-tr` and `style:diagonal-tl-br` inherit/reset independently. XLSX shares one
diagonal paint: conflicting colors/styles require loss permission, retaining top-left to bottom-right
and omitting the other line. Independent double-line widths also require diagnosed loss.
Padding, language, fallback-font lists and other properties are unsupported.
Explicit `style:text-align-source="fix"` uses inherited paragraph alignment (left when absent).
`value-type` aligns strings left and other fixed scalar types right, including booleans/errors.
The selector and paragraph alignment inherit independently. Formula value-type alignment requires
loss permission and uses native general alignment; caches cannot establish the recalculated type.
Conditional selector changes remain diagnosed exclusions. Without a selector, the existing
paragraph/native general alignment applies. Dormant type-dependent alignment is not kept for edits.
Rich numeric/boolean display text requires loss permission; its typed cache survives. Nested spans
inherit/reset font properties against the effective cell font. Underline type/style inherit separately.
Underline width `auto` and color `font-color` keep native sizing and the text-color binding.
Separate underline colors or thicknesses still require diagnosed loss.

Script profiles inherit independently; unspecified fields use the Latin profile. Literal cells,
notes and printed text select native fonts by the ODF script table. Weak characters follow the
preceding script, initially Latin; tabs and line breaks select Latin. Alias lookup keeps its source
part scope. Compiled text retains the selected fonts, without a dormant profile for later edits.
Font-source declarations and embedded font assets require diagnosed omission; the font names
remain. Conversion does not resolve installed fonts or fetch external font sources.

Different script profiles on formula results need loss permission: a cached type/value cannot
prove the font needed after recalculation. Lossy conversion retains Latin formatting. Number/text
pictures that need multiple script fonts also require loss permission; a fixed literal picture
using one font is supported. Relative font sizes and explicit script-type overrides are unmapped.

`style:use-window-font-color` selects native automatic text color independently of `fo:color`.
Explicit 100% opacity and Calc's zero-opacity marker paired with an explicit automatic-color
selector use native opaque text. Other text opacity values require loss permission.
RGB continues to inherit while automatic color is active; an authored `false` restores that RGB,
or black when none is bound. This applies to cell fonts, rich spans, notes and conditional colors.
The flattened native styles do not retain dormant RGB for future style edits. Automatic color is
system dependent; adaptive dark-background printing and general Excel behavior are unqualified.

Row-height/optimal-sizing flags and cached heights map without measuring text. An explicit default
sizing flag without a cached height uses 15 pt. Fixed column widths use 96-DPI maximum digit widths
for regular Arial 10/12, Aptos 11, Calibri 11, Times New Roman 11 and Verdana 10, in
1/256-character units. Other default cell fonts require a diagnosed Arial 10 approximation.
In Excel, inherited columns follow edits to the sheet default, including after unhiding.
A visible styled column with an implicit width uses a 96-DPI estimate of the native default.
A width declared by a named column style remains fixed. Calc can use its application
default when unhiding an inherited column from XLSX.
The displayed width varies with editor DPI and font substitution. Automatic and relative column
sizing are unsupported. The fallback cell style is Arial 10, General.

Table `style:writing-mode` retains horizontal column layout (`lr-tb`/`lr`, `rl-tb`/`rl`),
including table defaults, named parents and explicit resets. `page` selects the page layout's
horizontal direction; an absent table mode keeps the table default, independently of page direction.
Every saved workbook view receives the resolved direction. Cell addresses, formulas, values,
merges and text reading order remain independent. Vertical/sideways modes require diagnosed loss.

### Protection

By default, protected sheets retain the editing restrictions and permit selection of
locked and unlocked cells. Cell styles preserve locked/unlocked and hidden/visible formulas,
including inheritance, resets, row/column defaults and blank cells. These flags take effect when
the sheet is protected; formula results remain visible.
Supported conditional style maps preserve both protection flags, including resets against inherited
cell/row/column bases. The fixed cell format remains the fallback when no condition matches.

Calc's `loext:table-protection` preserves permissions to select locked/unlocked cells, insert or
delete rows/columns, and use filters or pivot tables. Values are `true`/`false`, with XML whitespace
permitted. Omitted options in a present element deny the operation; an absent element permits
selection. Historical `table`/`officeooo` aliases are accepted for the element and selection options.
Stored options on unprotected sheets remain inactive. Preserving a permission does not add support
for the content it governs, such as pivot tables.

Two-byte base64 keys with `table:protection-key-digest-algorithm` set to
`http://docs.oasis-open.org/office/ns/table/legacy-hash-excel` map directly to the XLSX legacy
verifier, including zero and stored verifiers on unprotected sheets. No password is recovered.
Other algorithms (including ODF's default SHA-1), second digests and incompatible key shapes
require loss permission; the warning states that the password requirement is omitted.

An explicit cell `table:protected="false"` leaves style protection intact. `true` requests an
independent edit restriction with no qualified native mapping; loss permission reports its omission.
Malformed flags fail under either policy. Whole-cell hiding also requires loss permission: the cell
stays locked with its formula hidden, but displayed content remains visible. A fixed hidden number
format cannot reproduce content reappearing on unprotect. Protection is an editing policy, not encryption.

### Conditional styles

Ordered table-cell maps support six numeric relational comparisons and between/not-between with
literal XML decimals. Exact operand spelling/order survives. Targets are common named cell styles
with inherited properties and declaring-part number formats. Differential formats retain font effect
resets, RGB/automatic text color, RGB fill, supported borders, non-temporal pictures and cell protection; unspecified
values inherit the base.

Conditional font effects must agree across scripts; incompatible overrides require diagnosed
Latin-effect fallback. Font face/size, alignment, thick/double outer-border changes and temporal picture changes require loss
permission; lossy mode retains supported formatting on the complete predicate. Checks use the
combined cell/row/column base. Cell maps mask row then column maps, even if no explicit predicate
matches. Sparse/blank bindings use compact rectangles without manufactured values.
Conditional diagonals retain a complete direction/paint group resolved against that base;
later base-format edits do not rebind inherited diagonal values. Pinned Calc renders the qualified
native rules. Excel PDF export can retain fixed diagonals despite correct `DisplayFormat` policies.

String/formula predicates, nested conditional targets, other style families, data bars, color scales
and icon sets are unsupported. An unsupported predicate omits the complete ordered mapping with
warnings. Fixed styling/data survives. Later editor style assignment does not rebuild ODF map bindings.

## Formulas and names

Prefixes resolve by namespace. Translation keeps grouping, strings, relative and
absolute references, sheets, whole axes, unions and intersections. Repeated cells
keep their authored addresses. Supported constant arrays keep type and position.
Numeric literals use exact binary64 arithmetic where Excel would change the
value. Recalculation happens in the editor.
Excel can flush subnormal inputs and results to zero.
[Excel floating-point limits](https://learn.microsoft.com/en-us/troubleshoot/microsoft-365-apps/excel/floating-point-arithmetic-inaccurate-result).

XLSX limits formulas to 8,192 characters, 64 nested functions and 255 arguments
per function, including generated syntax. Invalid grammar or bounds fail under
either loss policy. Dynamic spills and label references require loss permission.

An authored array formula with both dimensions keeps its fixed result rectangle,
including one-cell arrays. Supported expressions and typed constant arrays keep
their array evaluation context and stored cell values. A rectangle can crop the
result, repeat a singleton axis or show `#N/A` beyond the result. Overlaps with
other formulas or merges, including overlapping repeated anchors, fail under
either policy. Calc can display logical XLSX array results as numbers and give
them a numeric `TYPE` code.

The tables in this section list supported functions and their argument, reference
and editor limits. A prefix in the first column applies to every name in that row.

| Group | Names |
| --- | --- |
| Aggregation | SUM, AVERAGE, AVERAGEA, MIN, MINA, MAX, MAXA, COUNT, COUNTA, COUNTBLANK, PRODUCT, SUMSQ, SUMPRODUCT, SUBTOTAL |
| [Statistics](#statistical-formulas) | Sample and paired statistics, distributions and quantiles |
| Arithmetic | ABS, SQRT, POWER, MOD, QUOTIENT, GCD, LCM, INT, TRUNC, ROUND, ROUNDUP, ROUNDDOWN, MROUND, CEILING, FLOOR, EVEN, ODD, SIGN, EXP, LN, LOG, LOG10, DELTA, GESTEP, ERF, ERFC |
| Matrices | FREQUENCY, MDETERM, MINVERSE, MMULT, MUNIT, TRANSPOSE |
| Angles | SIN, COS, TAN, COT, CSC, SEC, ASIN, ACOS, ATAN, ATAN2, ACOT, PI, DEGREES, RADIANS |
| Bitwise | BITAND, BITOR, BITXOR, BITLSHIFT, BITRSHIFT |
| Combinatorics | FACT, FACTDOUBLE, COMBIN, COMBINA, MULTINOMIAL, PERMUT, PERMUTATIONA |
| [Finance](#finance) | Cash flow, depreciation, schedules and returns |
| Hyperbolic | SINH, COSH, TANH, ASINH, ACOSH, ATANH, ACOTH, COTH, SECH, CSCH |
| Logic/types | AND, OR, XOR, NOT, TRUE, FALSE, IF, IFERROR, IFNA, TYPE, ERROR.TYPE, ISERROR, ISERR, ISNA, ISNUMBER, ISTEXT, ISLOGICAL, ISBLANK, ISNONTEXT, ISFORMULA, ISREF, ISEVEN, ISODD, N, T, NA |
| Text/references | LEN, LEFT, RIGHT, MID, LOWER, UPPER, TRIM, CLEAN, CONCATENATE, EXACT, REPLACE, REPT, SUBSTITUTE, FIND, SEARCH, CHAR, CODE, UNICHAR, UNICODE, VALUE, NUMBERVALUE, FIXED, DOLLAR, TEXT, ROMAN, ARABIC, DECIMAL, BASE, ROW, COLUMN, ROWS, COLUMNS, INDEX, OFFSET, CHOOSE, SHEET, SHEETS, AREAS, CELL |
| Signed radix conversions | BIN2DEC, BIN2HEX, BIN2OCT, DEC2BIN, DEC2HEX, DEC2OCT, HEX2BIN, HEX2DEC, HEX2OCT, OCT2BIN, OCT2DEC, OCT2HEX |
| Criteria/lookups | DSUM, DCOUNT, DCOUNTA, DAVERAGE, DMIN, DMAX, DPRODUCT, DGET, DVAR, DVARP, DSTDEV, DSTDEVP, COUNTIF, SUMIF, AVERAGEIF, COUNTIFS, SUMIFS, AVERAGEIFS, LOOKUP, MATCH, VLOOKUP, HLOOKUP |
| Dates/durations | DATE, DATEDIF, DATEVALUE, TODAY, NOW, DAYS, DAYS360, YEARFRAC, EDATE, EOMONTH, YEAR, MONTH, DAY, WEEKDAY, WEEKNUM, ISOWEEKNUM, NETWORKDAYS, WORKDAY, TIME, TIMEVALUE, HOUR, MINUTE, SECOND |
| Other `COM.MICROSOFT.` aliases | CEILING, CEILING.MATH, CEILING.PRECISE, CHOOSECOLS, CHOOSEROWS, CONCAT, DROP, EXPAND, FILTER, FLOOR, FLOOR.MATH, FLOOR.PRECISE, HSTACK, IFS, ISO.CEILING, MAXIFS, MINIFS, NETWORKDAYS.INTL, SEQUENCE, SORT, SORTBY, SWITCH, TAKE, TEXTAFTER, TEXTBEFORE, TEXTJOIN, TEXTSPLIT, TOCOL, TOROW, UNIQUE, VSTACK, WORKDAY.INTL, WRAPCOLS, WRAPROWS, XLOOKUP, XMATCH |
| Calc calendar add-ins (`ORG.OPENOFFICE.`) | DAYSINMONTH, DAYSINYEAR, ISLEAPYEAR, MONTHS, WEEKS, WEEKSINYEAR, YEARS |

Scalar comparisons accept cells, literals, arithmetic and concatenation, plus
`INDEX` over one worksheet reference with default calendar settings. `IF`, `CHOOSE`,
`IFERROR` and `IFNA` can select these operands, including blanks. Booleans use 0/1.
Numeric comparisons honor Calc's near-equality tolerance and distinguish representable
integers. Text equality defaults to case sensitive. An explicit false flag uses the
editor's case-insensitive equality. Locale affects ordering. An explicit true flag
requires loss permission for ordered text or equality outside the scalar profile.
Errors propagate in evaluation order, with the right cell's error taking precedence
when both operands select error cells.

Single-cell array formulas can share comparisons across logical expressions and
homogeneous `IF` branches. Mixed-type `IF` conditions can share comparisons of one
repeated pair. Long logical formulas can share `INDEX` positions across lazy branches
and supported error handlers.

`IF` with only a condition returns a logical. A missing third argument supplies
logical `FALSE`, and an explicitly empty branch supplies numeric zero. Scalar
logical and rounding functions can share generated scopes for conditional text
operands. Composed `AND` and `OR` preserve eager errors and native range handling.
Mixed-type `IF` can keep a native outer conditional when its condition compares
one cell with a numeric literal of magnitude at least `1E-280` and one arm uses a
generated scope. This preserves the selected value's type in Calc.

`COM.MICROSOFT.IFS` and `COM.MICROSOFT.SWITCH` preserve ordered scalar branches and
use the editor's coercion and errors. `IFS` allows 127 pairs and treats an omitted
condition as false. `SWITCH` allows 126 pairs plus an optional default. Other omissions
and explicit unreduced ranges require loss permission. `IFNA` needs two scalar
arguments and uses its fallback only for `#N/A`. Other errors propagate.

With default calendar settings, direct worksheet `INDEX`, `ABS` and scalar arithmetic
support live selectors over a single worksheet reference. Scalar uses intersect the
selection at the caller. A complete `INDEX` argument to `SUM` reads the whole range,
counts logical cells, ignores text and preserves column-order errors. Omitted positions
default to zero on both axes and select the full reference. Arithmetic on cells and
literals (`+`, `-`, `*`, `/`, `%`) coerces numeric, logical, ISO date and clock text.
Positions round toward zero within signed bounds. Worksheet comparisons preserve
Calc's approximate rounding for numbers and ordinary decimal text. In other contexts
Excel can select a different position for decimal text close to an integer.

Worksheet, defined and authored-array `OFFSET` formulas keep live references.
Anchors can be names, nested `OFFSET`, explicit same-sheet ranges or
intersections, or reference-form `INDEX`, `IF` and `CHOOSE`. `INDEX` accepts
same-sheet reference lists and keeps two-argument row-vector selection.
`IF` and `CHOOSE` need scalar selectors and contiguous reference branches.
`IF` also accepts `#N/A` branches. Scalar and disjoint anchors require loss
permission. Selector positions follow Calc's near-integer rounding.

Geometry takes scalar operands. Empty offsets default to zero.
Omitted or empty dimensions keep the anchor size. Explicit dimensions must be
positive after Calc's near-integer rounding. Direct reference and literal
coercion errors follow Calc's reverse argument order.

Authored arrays preserve their fixed rectangles and saved values. Live Boolean
results become 1 or 0 in the rectangle. Calc can retain empty-cell behavior when
the array selects a physical blank. Excel recalculates that result as numeric
zero. `SUM` in an authored array and `SUMPRODUCT` count Boolean cells reached
through `OFFSET` and ignore text.
Arrays and `SUMPRODUCT` return a value error for invalid geometry and preserve
errors in valid referenced cells. Unqualified array consumers and formulas
needing multiple generated scopes require loss permission. See
[validation](#validation) for list sources and [saved results](#defined-names-and-saved-results)
for Calc-specific cache errors.

### Finance

#### Scalar cash flow and depreciation

Under default calendar settings, scalar finance functions accept `INDEX` over
one worksheet range. Row, column and area results intersect the caller.
Multi-area selections require loss permission.

| Functions | Inputs, defaults and error behavior |
| --- | --- |
| `FV`, `PV`, `PMT` | Scalar rates, periods, amounts and timing. Omitted balance and timing use zero. Nonzero timing pays at period start. `PMT` needs positive periods. Undefined powers or out-of-range results give `#NUM!`. Direct areas with multiple cells and reference operators require loss permission. |
| `IPMT`, `PPMT` | Same cash flow and timing rules. Fractional payment periods are allowed from 1 through the final payment. Other periods give `#VALUE!`. |
| `ISPMT` | Equal-principal interest. Allows signed and fractional periods. Period zero uses the full principal. Zero total periods give `#NUM!`. |
| `SLN`, `SYD` | Signed and fractional lives and periods. Zero life gives `#DIV/0!` in `SLN`. Lives 0 and −1 give `#NUM!` in `SYD`. |
| `DB`, `DDB` | `DB` rounds the rate to three decimals, caps life at 1,200 and defaults to 12 months in year one. `DDB` defaults to factor 2, accepts fractional periods within the life and respects salvage. Empty optional arguments give `#VALUE!`. |
| `VDB` | Fractional lives and interval boundaries, including negative salvage. Defaults to factor 2 and enabled straight-line switching. |
| `CUMIPMT`, `CUMPRINC` | Inclusive payment bounds use Calc's approximate floor. Rate and present value must be positive. Timing is 0 or 1. Blank cells supply zero and empty arguments give `#VALUE!`. |
| `EFFECT`, `NOMINAL` | At least one period before approximate flooring. `EFFECT` accepts a zero rate. `NOMINAL` requires a positive rate and gives `#VALUE!` at zero. |
| `RRI`, `PDURATION` | `RRI` requires positive periods and a nonzero starting value. Zero ending value yields −100%. Opposite-sign balances need a whole reciprocal period count. `PDURATION` requires positive inputs and can return negative durations. |
| `NPER` | Same scalar timing and cash flow rules as `PMT`. Equal and opposite balances give zero periods. Undefined real growth ratios give `#NUM!`. |
| `RATE` | Same cash flow and timing rules. The guess selects the root. An omitted guess starts at 10% with retries. Empty arguments and blank cells start at zero. Nonpositive periods give `#VALUE!`. Undefined rates or non-convergence give `#NUM!`. Nested `LET` scopes such as `FV` or `IF` require loss permission. |

`SLN` and `SYD` intersect rows, columns and foreign-sheet rectangles at the
caller's coordinates, including whole axes. A miss gives `#VALUE!` before
coercion. `SUMPRODUCT` and paired statistics accept rectangles and live `INDEX`
slices, including under `IFERROR` and `ISERROR`. Reduced arguments must match
shapes. Depreciation broadcasts singleton axes and returns `#VALUE!` beyond
shorter non-singleton operands. Arithmetic (`+`, `-`, `*`, `/`, `%`) crops
unequal non-singleton axes and also accepts cells and numeric or error literals.
Other array consumers require loss permission. Excel can reject numeric text
such as `1E308`.

#### Schedules and returns

- `FVSCHEDULE` accepts scalar rates, constant arrays, areas, intersections and
  `INDEX`. Ranges and arrays skip text, coerce logicals and turn errors into
  `#VALUE!`. Scalars coerce numerically and propagate errors. Bare names,
  unreduced computed areas and unions require loss permission.
- `IRR` and `MIRR` read payments by column. `IRR` skips blanks and text and
  accepts areas, named sequences and `INDEX` through 1,048,576 cells. A one-cell
  name gives `#VALUE!`. The guess selects the root, with up to 20 Newton steps.
  Non-convergence gives `#NUM!`. Mapping saved `Err:523` to `#NUM!` requires
  loss permission.
- `MIRR` accepts arithmetic on literal arrays. Zero and logicals each count as
  one period. Errors propagate. A missing sign gives `#VALUE!`,
  and undefined discounts or fractional powers of negative ratios give `#NUM!`.
  Conditional or computed worksheet areas require loss permission.
- `NPV` discounts from period one. Worksheet areas read by row and skip blanks
  and text. Constant arrays read by column and require numbers or logicals, each
  taking one period, including zero and false. Missing scalars count as zero and
  scalar text gives `#VALUE!`. Named areas and `INDEX` over explicit areas allow
  1,048,576 cells. Larger explicit areas and computed-area intersections require
  loss permission.
- `XNPV` and `XIRR` pair schedules by row and use truncated dates, the first
  date and a 365-day year. `XNPV` needs at least two pairs and equal counts.
  Text and blanks count as zero and logicals as 0/1. Rate errors propagate.
  Invalid schedules or discounts give `#VALUE!`. `XIRR` needs both payment
  signs. An omitted or empty-text guess uses 10%, a blank cell zero. Invalid
  schedules and non-convergence give `#VALUE!`. Nested `XIRR` requires loss permission.

Recalculation uses `LET`, `SEQUENCE` and `FILTER` for `IRR` and `NPV`, also
`HSTACK` for `NPV`, and `LET` and `SEQUENCE` for `XNPV`. Excel uses `REDUCE`
and `LAMBDA` for `RATE` and the `XIRR` retry grid. Pinned Calc uses native iteration.

Multi-sheet areas and unions require loss permission in `IRR`, `NPV`,
`XNPV` and `XIRR`.

### Scalar and text functions

#### Text conversion

These parsers use Microsoft 365 regex functions in Excel.

| Function | Live inputs and limits |
| --- | --- |
| `VALUE` | Qualified en-US numbers, currency, percentages, dates and clocks in worksheets with the default epoch. Dates use the workbook's two-digit year window. Arrays also use `MAP`. Excel returns `#NUM!` for nonzero subnormals. Editable text in names or validation, unions and multi-sheet references require loss permission. |
| `NUMBERVALUE` | Editable text and separators. Calc rules cover omitted separators, grouping before the decimal point, XML whitespace and trailing percentages. Excel also uses text functions and can round subnormals to zero, return `#VALUE!` or round large values to 15 significant digits. |
| `DATEVALUE`, `TIMEVALUE` | Scalar dates, clocks and date-times. `DATEVALUE` requires the default epoch and applies the two-digit year window to short numeric and month-name dates. `TIMEVALUE` requires default date settings. Local spellings can vary by editor. |

`FIXED` adds optional grouping and `DOLLAR` adds locale-specific currency.
Both format editable scalars with precision from −15 through 15. They floor
fractional precision and default to two places. An explicit empty `DOLLAR`
precision means zero places. The en-US currency pattern uses a leading minus.
Excel can return `#NUM!` on scaling overflow and `#VALUE!` for extreme finite
currency amounts. Currency and separators follow the editor locale.

`TEXT` takes an editable worksheet scalar and a format up to 128 characters.
`IF`, `IFERROR`, `IFNA` and `CHOOSE` can select among supported literal
formats. Number formats cover decimals, grouping, scaling, percentages,
scientific notation, quoted affixes, sign and zero sections, and two-section
negative thresholds. Calendar formats use the default epoch and the
Julian-to-Gregorian cutover. They cover `yyyy-mm-dd`, `yyyy/mm/dd`, `dd.mm.yyyy`,
both slash orders with two or four year digits, `yy`, `yyyy`, `mmm`, `mmmm`,
`ddd`, `dddd` and `NNNN`. Excel parses calendar text with Microsoft 365 regex
functions. Names and separators follow the editor locale. Arbitrary format
text and other format codes require loss permission.

Clock formats use hours, minutes, seconds, AM/PM and up to nine fractional
second digits. Standalone brackets such as `[hh]:mm:ss` display signed
elapsed time and return `#FMT` text above 4,294,967,295 seconds. A complete
date can prefix the clock with a space or a quoted or escaped `T`.
Brackets around clock fields stay visible in combined date-time formats.

Mixed fractions such as `# ?/?` use one to three `?` positions on each side
of the slash. Fixed denominators such as `# ?/16` accept integers 1–9999
without leading zeros. The result retains Calc's padding, rounding and
`#FMT` text for inputs of 2³² or greater. For editable inputs, date text
uses the default epoch and two-digit year window. Variable denominators
use Microsoft 365 array functions in Excel.

`COM.MICROSOFT.TEXTJOIN` and `COM.MICROSOFT.CONCAT` accept scalars and
rectangles. Unions and 3-D ranges require loss permission. `TEXTJOIN` allows a
rectangular delimiter, scalar skip-empty flag and 252 text arguments. `CONCAT`
reads in row order, treats omissions as empty text and nests above 253
arguments. The editor controls text coercion and result length.

`CONCAT`, `TEXTJOIN` and `CONCATENATE` preserve operand order in generated
`LET` formulas. Live conditional character offsets, concatenation and
reductions such as `SUM(LEN(...), LEN(...))` can share that scope. `EXACT`
recalculates as a logical in Excel and Calc.

`CLEAN` removes control and unassigned Unicode characters from a scalar. Blanks
become empty text, logicals become `1` or `0`, and errors propagate. It uses
`LET` and Unicode regex replacement. Unicode assignments and decimal separators
follow the editor.

`ORG.LIBREOFFICE.REGEX` uses Microsoft 365 regex functions with live worksheet
text and match positions. Patterns support case-sensitive literals, ranges,
nested unions, intersections and differences, common Unicode properties,
groups, alternation, quantifiers and anchors. Replacements can use numbered and
named captures. `IF`, `IFERROR`, `IFNA` and `CHOOSE` can select among authored
patterns and replacements. Later matches need a consuming or empty pattern.
Unsupported syntax, excess Excel regex nesting and unbounded pattern or
replacement text require loss permission.

`CHAR` and `CODE` use Calc's scalar UTF-8 rules and Microsoft 365 regex
functions in Excel. `CHAR` truncates numbers in [0, 256) and maps bytes above
127 to U+FFFD. `CODE` reads the first encoded byte of the leading UTF-16 code
unit or yields zero for empty text or a surrogate. Explicit areas and unions
require loss permission.

`UNICHAR` converts a scalar number to text, including NUL, noncharacters and
isolated UTF-16 surrogates. Excel uses `REGEXREPLACE` for NUL and noncharacters.
`UNICODE` reads the first code point of scalar text, including isolated surrogates. Logicals
use `1` and `0`. A hidden worksheet preserves Calc leading-digit rounding for
normal finite numbers. Subnormals use the editor's decoder.

`CLEAN` and `UNICHAR` accept live worksheet `INDEX` selectors with default
calendar settings. Zero positions intersect the caller. Areas without a scalar
selector require loss permission.

#### Numerals and radices

`ROMAN`, `ARABIC`, `DECIMAL` and `BASE` use scalar worksheet intersection
and calculate elementwise in qualified reductions. All four and
the signed radix mappings use `LET`. `ARABIC` and `DECIMAL` also use modern
array functions. Explicit reference operators and multi-sheet ranges require
loss permission. The same applies to defined expressions and validation
formulas for `ARABIC`, `DECIMAL`, `BASE` and signed radix conversions.

| Function | Rules |
| --- | --- |
| `ROMAN` | Formats 0–3999 in modes 0–4. Zero gives empty text. Omitted and blank modes use zero. Calc's approximate flooring and coercion apply, including logical modes 0/1. With the default epoch, ISO date text uses Calc serials, including January and February 1900. |
| `ARABIC` | Reads case-insensitive Calc ASCII numerals for 0–3999. Blank and empty text give zero. Invalid numerals, numbers and logicals give `#VALUE!`. |
| `DECIMAL` | Reads ASCII digits in bases 2–36 with leading spaces or tabs, hexadecimal `x` or `0x` prefixes and `h` suffixes, and binary `b` suffixes. Letter case is ignored. Blank and empty text give zero. Invalid digits give `#VALUE!`. Large values use editor binary64 precision. |
| `BASE` | Zero-pads nonnegative numbers in bases 2–36 with Calc coercion and approximate flooring. Excel preserves unsigned integers below `2^64`. Wider values use `SCAN`, with `MAP` for wide array elements. Literal widths over 32,767 that produce text require loss permission. Edited widths above that limit give `#VALUE!`. |
| Signed radix conversions | Use up to ten ASCII digits for binary, octal and hexadecimal inputs with two's-complement signs. Truncated widths must be 1–10. Empty text omits the width. A blank width cell supplies zero and gives `#VALUE!`. Calc rounding applies, including flooring negative fractions for `DEC2HEX`. Worksheets intersect first-operand ranges. Constant arrays can use a scalar width elementwise. Excel uses `REGEXTEST` for numeric and date text. |

#### Type and reference tests

`XOR` returns true for an odd number of nonzero numbers or true logicals.
Ranges, names and separate union members skip text and blanks. Direct text,
arrays with text and calls with no usable values yield `#VALUE!`. An omitted
position contributes false. Ordinary argument arithmetic uses scalar intersection.

`ERROR.TYPE` classifies the seven standard errors and returns `#N/A` for other
values. Complete scalar `SQRT`, `LN`, `LOG10` and `LOG` arguments preserve
Calc's `#N/A` classification of domain errors, directly or through one `IFNA`
with a literal value or qualified error fallback. Complete `IF`, `CHOOSE`,
`IFERROR` and `IFNA` arguments also classify directly selected scalar math
with literal, qualified error or direct-cell operands. The `CHOOSE` selector
and the primary argument for an `IFNA` fallback require a direct cell or
qualified constant. Branch selection stays lazy, and `IFERROR` catches
primary domain errors. `SWITCH` supports the same projection in paired
result arms with literal numeric match keys and a direct-cell or qualified
constant selector. An optional default uses the ordinary result mapping.
A two-argument `LOG`
classifier gives a first-operand error literal priority over a computed
base error. Direct multi-cell areas, unions and `ORG.OPENOFFICE.ERRORTYPE`
require loss permission.
`TYPE` returns 1 for numbers, 2 for text, 4 for logicals, 16 for errors
and 64 for arrays. Computed predicates retain their logical type, including
inside supported scalar `IF` branches. Formula references use their evaluated
type. Scalar computed-pattern `XLOOKUP` retains Calc's code 8 for successful
formula references. Calc XLSX import may also classify stored logicals as 8.
Scalar areas intersect the caller or return `#VALUE!` on a miss. Direct
unions and multi-sheet ranges require loss permission. Calc can repeat an
array type code in `SUMPRODUCT` where Excel uses one scalar code.

`N` keeps numbers, maps logicals to 1/0 and returns zero for text and blanks.
`T` keeps text and returns empty text for numbers, logicals and blanks. Both
propagate errors and require loss permission for explicit multi-cell areas or
reference operators in their scalar arguments.

`ISFORMULA` tests single-cell references, including qualified names and reference
expressions, even when the formula returns an error. Value expressions and invalid
selections return false. Explicit multi-cell operands and reference operators
require loss permission. Scalar `IF`, `IFERROR`, `IFNA` and `CHOOSE` preserve the
selected cell across nested branches, omitted `IF` branches and live `INDEX`
selections over named ranges. `ISREF` tests reference identity, including ranges
and unions. Both accept live worksheet `INDEX` positions in scalar worksheet
formulas with default calendar settings. `ISFORMULA` intersects at the caller for
zero positions. `ISREF` checks geometry even when a selected cell contains an error.

Saved `[#REF!]` references and `#REF!` literals keep their error in value
expressions and error handlers. Geometry queries on a saved error use the
editor's invalid-argument result (`Err:504` in Calc and `#VALUE!` in Excel).
`OFFSET` reports a position or size error before the invalid reference.

`SHEET` returns the authored index of the current sheet, the first sheet in a
reference or a case-insensitive text name. `SHEETS` counts authored sheets in
a reference or, with no argument, the workbook. Indexes, counts and lookups
exclude generated helper sheets even after tabs move. Three-dimensional
references follow the editor's endpoint updates when sheets move.
Invalid types and missing names return `#VALUE!`. Operand errors propagate.
Generated ordinal worksheets cannot take the name of a referenced sheet.
References to a sheet absent from the source workbook evaluate to `#REF!` for
cells and `#NAME?` for ranges. `IFERROR` catches calculated errors but passes
through a selected absent cell reference. Unions with a selected absent
worksheet operand yield a catchable error. In scalar `SUM` formulas, a
reference union can contain one `IF` that selects between a live cell and
an absent cell using a supported scalar comparison or `TRUE()`, `FALSE()`,
or `NA()`. The live branch counts logical cell values as numbers and
preserves the order and repetitions of the referenced cells. The union
may be parenthesized and can appear alongside numeric literals in the
`SUM` argument list. A bare cell condition requires loss permission
because text-to-logical conversion can differ between editors.
Reference queries preserve resolved union errors, including `CELL`,
`AREAS`, `SHEET`, `SHEETS`, fixed `OFFSET` geometry and qualified `INDEX`
positions. On an absent or failed anchor, `OFFSET` also supports scalar
`IF` positions and sizes that select bounded integers or explicit errors.
`ERROR.TYPE` classifies a complete `OFFSET` argument, directly or through
`IFNA` with a literal value or qualified explicit error fallback. Live fallback
cells, arithmetic within this classifier argument, raw cell positions and
live range geometry with an absent endpoint require loss permission.
`:` ranges used as complete arguments follow the outermost live reference
endpoints, including across sheets. Calc's multi-argument `SHEETS` form adds
each authored span count, including repetitions and overlaps.
`!` intersects bracketed single-sheet references, qualified selectors and
cross-sheet ranges built from live selectors. Empty intersections return
`#NULL!`. Intersections that need the grid bounds of a native 3-D range
require loss permission.
`~` preserves each area, including duplicates. Ranges over lists cover
every endpoint. List intersections retain each nonempty pair. A single
surviving area supplies the index or count. Multiple areas passed to a
sheet query return `#VALUE!`.
`AREAS` counts the surviving areas of one reference argument. A 3-D range
counts as one area, and `~` retains duplicate and overlapping members
across sheets. A scalar value gives `#VALUE!`. Referenced cell contents
leave the count unchanged. Defined names used as `AREAS` reference
operands require loss permission.
In scalar formulas, `IFERROR` and `IFNA` can select a reference for these
queries, including through scalar `IF` and `CHOOSE` branches. Array error
tests and primary operands with unknown extent require loss permission.

`CELL` accepts literal `COL`, `ROW`, `SHEET`, `ADDRESS`, `CONTENTS` and
`TYPE`. Use a single-sheet range, fixed range name or qualified `INDEX`,
`OFFSET`, `IF`, `CHOOSE`, `IFERROR` or `IFNA` reference. Scalar error
selectors test the range at its intersection with the caller. The query
uses the selected range's top-left cell. `ADDRESS` gives absolute A1 text.
Its cross-sheet qualifiers follow sheet renames and use Microsoft 365 text
and regex functions in Excel. `CONTENTS` returns blank cells and logicals
as numbers and preserves text, numbers and errors.

`TYPE` returns `b` for blanks, `l` for text including empty strings, and
`v` for numbers, logicals and cells with errors. An omitted reference or
a reference to the formula cell returns `v`. A failed reference passes
through its error. Out-of-grid `OFFSET` uses each editor's native error
code. An explicit empty reference returns `#REF!`. Omitted references for
position queries and `ADDRESS` use the formula cell. Other properties
require loss permission.

#### Arithmetic and rounding

Recalculation for the groups in this table requires `LET`. Explicit unreduced
ranges require loss permission for scalar-only groups. The rows identify the
additional range and array contexts.

| Functions | Rules |
| --- | --- |
| `BITAND`, `BITOR`, `BITXOR`, `BITLSHIFT`, `BITRSHIFT` | Scalar operands round down. Rounded masks and values to shift must be unsigned 48-bit integers. Negative counts reverse direction. Wide right shifts clear the value. Left shifts scale by powers of two within the editor's numeric limits. |
| `COT`, `CSC`, `SEC` | One scalar radian argument. Angle reduction improves precision near poles. Magnitudes above 2⁶⁴ give `#VALUE!`. `COT` and `CSC` give `#NUM!` at zero. |
| `DELTA`, `GESTEP` | Numeric equality and threshold tests. Omitted or empty-text second operands use zero. |
| `EVEN`, `ODD`, `ISEVEN`, `ISODD` | One scalar argument with error propagation. `EVEN`/`ODD` use Calc's near-integer approximation, round away from zero, accept numeric and logical text, and use zero for blanks. The predicates accept numbers and logicals and return an error for text or a blank reference. With default calendar settings, live `INDEX` selectors can use cells or calculations over one worksheet range. Zero selects a row, column or area and uses caller intersection. |
| `QUOTIENT`, `MROUND` | Two scalar operands. `QUOTIENT` approximates near integers before truncating. `MROUND` uses Calc's rounding to a multiple, including opposite signs and decimal midpoints. Blanks supply zero. Formula-produced empty text and overflow give `#VALUE!`. For valid operands, `QUOTIENT` gives `#VALUE!` at a zero divisor and `MROUND` gives zero at a zero multiple. Calc's XLSX importer can change precedence when both operands fail and `IF` or `CHOOSE` selects a cell reference. |
| `MOD` | Calc's approximate floor and subtraction keep the divisor's sign on the remainder. A zero divisor gives `#DIV/0!`. Non-finite or out-of-range results give `#VALUE!`. Blanks and explicitly empty arguments use zero. Supports worksheet intersection and elementwise `SUMPRODUCT` within editor numeric limits. |
| `MUNIT` | Builds an identity matrix from a scalar dimension. Calc numeric coercion and near-integer flooring apply. Dimensions with unqualified array shapes require loss permission. |
| `MDETERM` | Square matrices of numbers and logicals. Text and blanks yield `#VALUE!`. Computed matrices require worksheet array evaluation and cannot share a scalar formula with an implicitly intersected range or name. Defined expressions and validation bounds require scalar operands with fixed references. Extreme or near-singular results can differ by editor. |
| `MINVERSE` | Same operand and evaluation limits as `MDETERM`. Supplies the inverse to array consumers and fixed result ranges. A native singular-inverse error becomes `#VALUE!` when the editor computes a zero determinant. |
| `MMULT` | Multiplies numeric and logical matrices. Expression errors take priority. Text, blanks and mismatched dimensions yield `#VALUE!`. Matrix-cell errors propagate by result position. Worksheet evaluation uses arrays. Defined expressions and validation bounds require fixed scalar operands. |
| `TRANSPOSE` | Swaps rows and columns in worksheet formulas. Strict mode accepts operands known to produce values and direct dimension queries. Operands that can contain physical blanks require loss permission and return empty text for those positions. Worksheet array evaluation can conflict with neighboring implicit intersections. |
| `COM.MICROSOFT.FILTER` | Selects rows or columns through a live mask. Positive numbers and true select. Text and errors in the mask produce errors. The fallback can be a value or an array. Data or fallback operands that can return physical blanks require loss permission and substitute empty text. |
| `COM.MICROSOFT.SEQUENCE` | Generates live row-major progressions with scalar dimensions, start and step. Omitted operands default to 1. Dimensions are truncated using Calc's rounding rules and must fit the XLSX grid. Authored result rectangles stay fixed. |
| `COM.MICROSOFT.SORT` | Sorts rows or columns through live field indexes and orders, including matrix controls. The first occurrence of each field determines its order. Strict mode accepts qualified numeric and logical fields with text in companion cells. Potential text or error keys, physical blanks in returned data, matrix direction flags and some singleton type queries require loss permission. |
| `COM.MICROSOFT.SORTBY` | Sorts rows or columns by live keys, with stable ties, scalar orders and fixed result rectangles. Strict mode accepts numeric and logical constant keys and supported type predicates. Potential text or error keys, physical blanks in returned data, matrix orders and some singleton type queries require loss permission. |
| `COM.MICROSOFT.UNIQUE` | Keeps the first occurrence of each row or column, or only those that occur exactly once. Scalar flags stay live. Strict mode accepts qualified numeric, logical and simple text keys. Physical blanks, locale-sensitive keys, and matrix-valued flags require loss permission. |
| `COM.MICROSOFT.TAKE`, `COM.MICROSOFT.DROP` | Slices a rectangular value array with live scalar counts. Positive counts operate from the start of an axis, negative counts from the end, and an omitted axis stays intact. The authored result rectangle is preserved. Physical blanks in returned data become empty text with a warning. Counts that can return multiple cells require cached results. |
| `COM.MICROSOFT.CHOOSEROWS`, `COM.MICROSOFT.CHOOSECOLS` | Selects, reorders or repeats rows or columns using signed indexes. Scalar and rectangular selectors stay live. A selector matrix is read down each column in turn. Physical blanks in returned data become empty text with a warning. |
| `COM.MICROSOFT.EXPAND` | Pads a rectangular array with a live value and dimensions, including dimension arrays read at each output position. Omitted axes keep their size. Copied physical blanks become empty text with a warning. Grid-ending dimension ranges in array context and mixtures of dimension arrays with implicitly intersected ranges require cached results. |
| `COM.MICROSOFT.HSTACK`, `COM.MICROSOFT.VSTACK` | Appends live values and rectangular arrays. Gaps between unequal inputs return `#N/A`. Referenced errors stay in position. Copied physical blanks become empty text with a warning. |
| `COM.MICROSOFT.TOCOL`, `COM.MICROSOFT.TOROW` | Flattens a rectangle in row or column order with live flags, including arrays of flags read at each result position. Ignore modes can remove physical blanks, errors, or both. Formula-produced empty text stays in the result. An empty selection returns `#N/A`. Copied physical blanks become empty text with a warning. The unfiltered vector must fit the XLSX axis. Grid-ending flag ranges in array context require cached results. |
| `COM.MICROSOFT.WRAPCOLS`, `COM.MICROSOFT.WRAPROWS` | Wraps a vector into columns or rows with live counts and padding, including arrays of flags read at each result position. The requested count determines padding even when it exceeds the vector length. Omitted padding gives `#N/A`, and an explicit empty padding argument gives zero. Copied physical blanks become empty text with a warning. Output must fit the XLSX grid. Grid-ending flag ranges in array context require cached results. |
| `COM.MICROSOFT.TEXTBEFORE`, `COM.MICROSOFT.TEXTAFTER` | Extracts text at live delimiter matches. Rectangular delimiters use column order, and the first delimiter wins at a shared position. Negative instances count back through the forward matches. Case mode, end matching and fallback stay live. Other arguments are scalar. Intermediate match arrays must fit the XLSX grid. |
| `COM.MICROSOFT.TEXTSPLIT` | Splits rows first, then columns within each row. Live delimiter rectangles use column order for ties and read text entries. Empty-field and case modes stay live. Uneven rows use text padding or `#N/A` when padding is omitted. Text, modes and padding are scalar. Intermediate arrays and the generated formula must fit XLSX limits. |
| `GCD`, `LCM` | Live scalars, worksheet ranges, reference unions, names and integer constant arrays. Ranges skip text and blanks. Scalars coerce numeric and logical values, and omitted arguments use zero. Negative inputs give `#VALUE!`. LCM divides before multiplying, with live intermediates rounded to the editor's number format. Ranges, names and calls with more than two operands require native `REDUCE` or `LAMBDA` support. |
| `SQRT`, `LN`, `LOG10`, `LOG`, `ASIN`, `ACOS`, `EXP` | Calc coercion and worksheet intersection, including elementwise `SUMPRODUCT`. Blank cells and empty literal cells supply zero. Formula-produced empty text, negative square roots, nonpositive logarithm inputs and invalid bases give `#VALUE!`. A one-argument `LOG` uses base ten. An empty argument in two-argument `LOG` supplies zero. |
| `FACT`, `FACTDOUBLE` | One scalar operand with Calc-style rounding near integers. Rounded values above 170 and 300, respectively, yield `#VALUE!`. `FACT` also rejects negatives. |
| `COMBIN`, `COMBINA`, `PERMUT` | Calc's near-integer floor and rejection of selecting more items than supplied, including in `COMBINA`. `COMBINA(0;0)` yields zero. Recalculation also uses `SEQUENCE`. Matrix `PERMUT` has additional rules below. |
| `PERMUTATIONA` | Both operands use Calc's near-integer floor. Negatives yield `#VALUE!` and zero selections yield one. In `SUMPRODUCT`, paired statistics and supported matrix contexts, singleton axes broadcast and missing positions in unequal operands give `#VALUE!`. Unequal arrays also use `SEQUENCE`. |
| `MULTINOMIAL` | Scalars, rectangular ranges and constant arrays. The first operand uses Calc's signed 32-bit coercion, with separate rounding for later operands. Excel also uses `LAMBDA`, `REDUCE`, `HSTACK` and `SEQUENCE`. Unions and three-dimensional ranges require loss permission. |

The rounding forms in the next table use `LET` and Calc's near-integer
approximation. Explicit unreduced ranges require loss permission. Sign checks
use operand signs even when the product would underflow in Calc.

| Forms | Sign and mode |
| --- | --- |
| `CEILING`, `FLOOR` | OpenFormula sign constraint. Omitted significance uses one and explicit zero significance yields zero for valid operands. Mode changes rounding direction for negative values. |
| `CEILING.MATH`, `FLOOR.MATH` | Ignore the significance sign and accept mode. |
| `CEILING.PRECISE`, `FLOOR.PRECISE`, `ISO.CEILING` | Absolute significance and mathematical direction. |
| `COM.MICROSOFT.CEILING`, `COM.MICROSOFT.FLOOR` | Legacy two-argument rules permit positive significance for a negative value. Legacy `FLOOR` with zero significance and nonzero value yields `#VALUE!`. |

`ACOT`, `DEGREES` and `RADIANS` take one scalar. `ACOT` returns principal radians.
Hyperbolic functions also take one scalar. `COTH`, `SECH` and `CSCH` use reciprocal
`TANH`, `COSH` and `SINH` with `LET`. `COTH` and `CSCH` return a numeric error at
zero. Editor precision, coercion and domain errors apply. Explicit unreduced
ranges in these functions require loss permission.

`POWER` and `^` keep grouping and use Calc's scalar coercion. Zero to the power
zero returns one. Negative bases accept integer exponents and approximate
reciprocals of odd integers. The scalar rules use `LET` when needed. Calc keeps
its native range behavior, which can vary by platform and formula grouping.
Excel returns `#NUM!` when a nonzero base raised to a nonzero exponent yields
a magnitude below its normal range. In matrices, singleton axes broadcast
and other axes crop to the shorter extent with `TAKE`. For negative bases, two
matrix operands require integer exponents. One matrix can also take odd roots.
Calc's matrix coercion and errors apply. Precision near numeric limits and in the
subnormal range depends on the editor.

Matrix `PERMUT` in `SUMPRODUCT` and paired statistics follows `PERMUTATIONA`'s
shape rules. It multiplies factors in Calc order and yields `#NUM!` on overflow.
Direct operands and products of live calls can share factor calculation while
keeping grouping, operand errors and the overlap of unequal non-singleton axes.
Products of at least three calls can use `INDEX` with a rectangular reference
and in-range integer literals to supply a cell, row, column or full range.
Recalculation uses `VSTACK`, `HSTACK` and `TAKE`.

#### Product sums and subtotals

`SUMPRODUCT` evaluates each computed argument once and sums corresponding
products. Mismatched rows or columns yield `#VALUE!`. Logicals use 1/0, blanks
and text use zero, and errors propagate even beside a zero factor. With a live
depreciation slice in an operand, text skips the entire position, including cell errors there.
Within each argument, arithmetic and comparisons retain array evaluation and
scalar broadcasting. Rectangular constant arrays are supported. Up to 255
arguments fit within the formula limit. Wide calls keep literals and references
direct and split computed operands across `LET` scopes as needed. Pinned Calc
can reject nested native `LET` scopes in compound formulas.

`SUBTOTAL` takes literal codes 1–11 or 101–111 and explicit same-sheet references
per argument. Both groups exclude mapped filter-hidden rows and nested subtotals.
Codes 101–111 also exclude manually hidden rows. With codes 1–11, manually hidden
rows within an AutoFilter or filter-hidden rows outside the mapped range require
loss permission. XLSX's single row-hidden flag can lose the distinction on import.
Lossy conversion omits the affected formula and keeps its saved value.

### Statistical formulas

`FREQUENCY` keeps live worksheet or array inputs and a column of inclusive bin
limits. Counts follow authored order with overflow. The first duplicate bin
takes its boundary's count.
Referenced blanks and text are skipped, logicals count as 1/0 and bin errors
precede data errors. Empty bins return one count. Fixed result rectangles stay
fixed. `LET` and dynamic array functions recalculate the counts.

Both arguments accept bracketed reference lists in source order, including repeats
and cross-sheet areas. Lists exceeding one XLSX column, standalone horizontal
bins, 3-D areas, computed list members, defined expressions and validation rules
require loss permission.

Excel numeric aggregates usually skip referenced blanks, text and logicals.
Direct logicals and numeric text coerce, and errors propagate. Functions ending
in A count referenced and literal text as zero, logicals as 1/0, and skip blanks.
Scalar selectors require loss permission for direct areas or unions.

| Formulas | Sample and selector rules |
| --- | --- |
| `MEDIAN` | At least one nonempty argument. Empty numeric samples yield `#NUM!`. |
| `MODE` | `MODE.MULT` selects the smallest tied mode or `#N/A` for no repeats. Logicals count as 1/0 and omitted arguments as zero. Ranges, names, arrays and unions of separate references skip text and blanks. Direct text gives `#VALUE!`. Live samples use `LET` and may use `SEQUENCE`. |
| `NORMDIST`, `NORMINV`, `STANDARDIZE`, `LEGACY.NORMSDIST`, `LEGACY.NORMSINV`, `COM.MICROSOFT.NORM.DIST`, `COM.MICROSOFT.NORM.INV`, `COM.MICROSOFT.NORM.S.DIST`, `COM.MICROSOFT.NORM.S.INV` | Normal density, cumulative probability, quantiles and standard scores. An absent `NORMDIST` flag selects cumulative probability. An empty flag selects density. |
| `LOGNORMDIST`, `LOGINV`, `COM.MICROSOFT.LOGNORM.DIST`, `COM.MICROSOFT.LOGNORM.INV` | Absent mean and deviation default to zero and one. An empty deviation is zero. Cumulative probability is zero at nonpositive inputs. Density at those inputs and inverse probabilities outside (0, 1) yield `#NUM!`. |
| `POISSON`, `COM.MICROSOFT.POISSON.DIST` | Nonnegative count and positive mean. An absent `POISSON` flag selects cumulative probability. An empty flag selects mass. |
| `BINOMDIST`, `COM.MICROSOFT.BINOM.DIST` | Four arguments choose mass or lower cumulative probability. Successes range from zero to the trial count and probability from zero to one. Zero trials and endpoint probabilities give exact results. |
| `BINOM.DIST.RANGE` | Mass for one count or an inclusive interval for two. An explicit empty upper bound supplies zero. Excel computes the interval natively. Pinned Calc may fail to import it. |
| `CRITBINOM`, `COM.MICROSOFT.BINOM.INV` | Smallest success count whose cumulative probability reaches the threshold. Zero trials or either probability at zero give zero. Other probability endpoints give the trial count. |
| `NEGBINOMDIST`, `COM.MICROSOFT.NEGBINOM.DIST` | The legacy mass function accepts Calc's signed counts with a sum greater than one. The four-argument form requires nonnegative failures and positive successes. Both accept probability endpoints. Excel can retain small positive probabilities that Calc rounds to zero. |
| `HYPGEOMDIST`, `COM.MICROSOFT.HYPGEOM.DIST` | The fifth argument selects cumulative probability and is optional for `HYPGEOMDIST`. Valid but impossible outcomes have zero mass. For large populations the fallback covers sample or success groups, or their complements, of up to 512. |
| `WEIBULL`, `COM.MICROSOFT.WEIBULL.DIST` | Density and cumulative probability for nonnegative values and positive shape and scale. At zero, density is `1/scale` for shape one, zero above one and `#NUM!` below one. Scaling retains small probabilities and wide finite densities. |
| `EXPONDIST`, `COM.MICROSOFT.EXPON.DIST` | Positive rate. Negative values give zero. An omitted `EXPONDIST` selector gives cumulative probability and an empty selector gives density. Scaling retains small probabilities and finite tail densities. |
| `GAMMA`, `GAMMALN`, `COM.MICROSOFT.GAMMALN.PRECISE` | Gamma accepts positive values and negative nonintegers, with precise results near integer poles. Log gamma requires positive values and retains small results around one and two. |
| `ERF`, `ERFC`, `COM.MICROSOFT.ERF.PRECISE`, `COM.MICROSOFT.ERFC.PRECISE` | Error and complementary error functions. A second `ERF` argument supplies a signed interval's upper endpoint. Absent or empty uses one argument. Recalculation retains precision in narrow intervals and same-sign tails. |
| `FISHER`, `FISHERINV` | Fisher's correlation transform requires an input strictly between −1 and 1. Its inverse accepts any finite number. Both calculate pointwise in authored arrays. |
| `GAMMADIST`, `COM.MICROSOFT.GAMMA.DIST` | Density and cumulative probability for positive shape and scale. Negative inputs give zero for `GAMMADIST` and `#NUM!` for the Microsoft alias. An omitted `GAMMADIST` selector requests cumulative probability. At zero, density is singular for shapes below one and gives `#DIV/0!`. Scaling preserves finite tails and resolves the distance from large means. |
| `GAMMAINV`, `COM.MICROSOFT.GAMMA.INV` | Quantiles for probabilities in [0, 1) and positive shape and scale. Log refinement and scaling retain small quantiles. From shape 8,192, uses a normal-quantile expansion. |
| `CHISQDIST`, `COM.MICROSOFT.CHISQ.DIST` | Left-tail probability or density. An omitted `CHISQDIST` selector requests cumulative probability. Degrees of freedom use Calc's approximate floor. Both return zero at the origin. On negative inputs, the OpenFormula spelling returns zero and the Microsoft spelling gives `#NUM!`. The Microsoft spelling also limits degrees of freedom to 10¹⁰. |
| `LEGACY.CHIDIST`, `COM.MICROSOFT.CHISQ.DIST.RT` | Right-tail probability with the same degree flooring. The OpenFormula spelling gives one for nonpositive inputs. The Microsoft spelling gives `#NUM!` for negative inputs. At large degrees of freedom, the calculation uses a scaled gamma-tail approximation. |
| `CHISQINV`, `LEGACY.CHIINV`, `COM.MICROSOFT.CHISQ.INV`, `COM.MICROSOFT.CHISQ.INV.RT` | Chi-square quantiles with Calc degree flooring. The left inverse returns zero at probability zero and accepts probabilities below one. The right inverse returns zero at probability one and requires a positive probability. Extreme tails use log-domain refinement. From 16,384 degrees of freedom, a normal-quantile expansion supplies the result. |
| `LEGACY.CHITEST`, `COM.MICROSOFT.CHISQ.TEST` | Right-tail probability for paired actual and expected frequencies. Samples need matching rectangles. See the pair and numeric rules below. |
| `LEGACY.TDIST`, `COM.MICROSOFT.T.DIST`, `COM.MICROSOFT.T.DIST.RT`, `COM.MICROSOFT.T.DIST.2T` | Student’s t density and tails with Calc degree flooring. The modern left and right forms accept signed arguments. The legacy and two-tailed forms require nonnegative arguments. Logarithmic scaling preserves small densities and tail probabilities. |
| `TINV`, `COM.MICROSOFT.T.INV`, `COM.MICROSOFT.T.INV.2T` | Student’s t quantiles with Calc degree flooring. The signed inverse requires probabilities strictly between zero and one. The two-tailed inverses also accept one and then return zero. Log-domain refinement preserves extreme quantiles. |
| `TTEST`, `COM.MICROSOFT.T.TEST` | One- and two-tailed probabilities for paired, pooled-variance and unequal-variance (Welch) tests. Live scalar selectors use Calc's approximate floor. See sample rules below. |
| `FDIST`, `LEGACY.FDIST`, `COM.MICROSOFT.F.DIST`, `COM.MICROSOFT.F.DIST.RT` | F density and tails with Calc degree flooring. Each rounded degree must be in [1, 10¹⁰). An omitted or empty selector requests cumulative probability. `FDIST` returns zero for negative inputs. The other forms return `#NUM!`. Pointwise tails use worksheet reshape and matrix functions within the consumer’s array limits. |
| `FINV`, `LEGACY.FINV`, `COM.MICROSOFT.F.INV`, `COM.MICROSOFT.F.INV.RT` | F quantiles with the same degree bounds. Left quantiles accept [0, 1) and return zero at zero. Right quantiles accept (0, 1] and return zero at one. Log-domain refinement preserves extreme quantiles. |
| `FTEST`, `COM.MICROSOFT.F.TEST` | Two-tailed test for equality of variances. Each sample needs at least two values and positive variance. The calculation retains subnormal variances in scaled units. |
| `ZTEST`, `COM.MICROSOFT.Z.TEST` | One-sided upper-tail Z-test. Accepts an optional positive population standard deviation. See the sample rules below. |
| `BETADIST`, `COM.MICROSOFT.BETA.DIST` | Beta density and cumulative probability on [0, 1] or explicit bounds. Shapes must be positive and the lower bound must precede the upper bound. `BETADIST` defaults to cumulative probability. An explicit empty selector uses density. Outside the interval, `BETADIST` gives zero density and saturates cumulative probability. The Microsoft spelling gives `#NUM!`. |
| `BETAINV`, `COM.MICROSOFT.BETA.INV` | Beta quantiles on [0, 1] or explicit increasing bounds. Shapes must be positive and probabilities must be in [0, 1]. Probabilities of zero and one return the respective bounds. Concentrated shapes are evaluated in the authored interval. |
| `PHI`, `GAUSS` | Standard normal density and centered cumulative probability. Very large finite inputs round to zero for density and to signed one-half for the centered probability. Excel rounds subnormal results to zero. |
| `CONFIDENCE`, `COM.MICROSOFT.CONFIDENCE.NORM`, `COM.MICROSOFT.CONFIDENCE.T` | Normal and Student’s t margins. Alpha in (0, 1), positive deviation and sample size at least one after Calc's approximate floor. Student’s t at size one gives `#DIV/0!`. Lower-tail inversion and scaling retain small probabilities and wide finite margins. |
| `SMALL`, `LARGE` | Two nonempty arguments. Scalar rank can use a reduction such as `SUM(area)`. `SMALL` floors rank and `LARGE` rounds it away from zero. Invalid ranks and empty numeric samples yield `#NUM!`. |
| `PERCENTILE`, `QUARTILE`, `COM.MICROSOFT.PERCENTILE.INC`, `COM.MICROSOFT.PERCENTILE.EXC`, `COM.MICROSOFT.QUARTILE.INC`, `COM.MICROSOFT.QUARTILE.EXC` | Ranges, unions and rectangular constants with scalar selectors. Quartile indices round down before validation. |
| `RANK`, `COM.MICROSOFT.RANK.EQ`, `COM.MICROSOFT.RANK.AVG` | Ranges, unions and rectangular constants. Scalar value and order. Omitted or zero order is descending. Other orders are ascending. `RANK.AVG` averages ties. The others use the first tied rank. Direct sample text stays text. |
| `PERCENTRANK`, `COM.MICROSOFT.PERCENTRANK.INC`, `COM.MICROSOFT.PERCENTRANK.EXC` | Ranges, rectangular constants and unions of separate areas. Value and precision are scalar. Precision defaults to three significant digits and otherwise floors to at least one. Interpolates between distinct neighbors, uses the first exact tie and returns 1 for a singleton match. |
| `GEOMEAN`, `HARMEAN` | Ranges, rectangular constants and explicit unions via `LET`. Both need a number and check errors before the domain. Direct text gives `#VALUE!`. `GEOMEAN` accepts nonnegative samples and returns zero if any value is zero. `HARMEAN` needs positive samples and scales reciprocals. |
| `TRIMMEAN` | Ranges, rectangular constants, unions and contiguous sheet spans. Trims equally at both ends. The scalar cutoff is in [0, 1). `LET` checks a live cutoff before reading the sample. Cross-sheet unions use `TOCOL` and `VSTACK`. Stacks over the XLSX row limit and three-dimensional union members require loss permission. |
| `STDEV`, `VAR`, `STDEVP`, `VARP` | Nonempty arguments. Sample variants use `n-1` with at least two numbers. Population variants use `n` with at least one number and give zero for a singleton. |
| `AVEDEV`, `DEVSQ` | Mean absolute and summed squared deviations from the mean, respectively. Both use population sample and coercion rules, including zero for a singleton. |
| `STDEVA`, `STDEVPA`, `VARA`, `VARPA`, `AVERAGEA`, `MINA`, `MAXA` | Ranges, rectangular constants and unions, with the A-function text and logical rules above. |
| `SKEW`, `SKEWP`, `KURT` | At least three numbers for sample and population skewness and four for adjusted excess kurtosis. `SKEWP` maps to `SKEW.P`. Excel gives `#DIV/0!` for inadequate counts or zero spread. |

`MODE`, `PERCENTRANK`, `GEOMEAN` and `HARMEAN` require loss permission for
3-D samples and embedded unions. Poisson, binomial mass and quantile, negative
binomial and hypergeometric counts use Calc's approximate floor. Excel can
disagree at large counts or return `#NUM!`. Hypergeometric arrays use `MAP`,
which can return `#NAME?` in pinned Calc.

Recalculation differs by editor. Calc can include referenced logicals, reject
direct numeric text, return zero for empty deviations and give `#VALUE!` for
invalid `SMALL` or `LARGE` ranks. Empty samples and zero spread can differ.
Excel can round large midpoints or overflow finite results. Calc can lose
precision on nearby large values. Conversion retains the saved cache.

Paired ranges must match both dimensions. `CORREL` and `PEARSON` measure
correlation, `COVAR` population covariance, and `SLOPE`, `INTERCEPT`, `RSQ`,
`FORECAST` and `STEYX` regression. `FORECAST` needs a scalar prediction.
Ordinary ranges use Excel rules and give `#N/A` for mismatched shapes.
With live depreciation slices, mismatches, empty samples and fewer than three
`STEYX` pairs give `#VALUE!`.

Live depreciation slices, `SUMX2MY2` and `SUMX2PY2` skip text or blank pairs and
count logicals as 1/0. The `SUMX` functions accept rectangular constants and
give `#VALUE!` for mismatched shapes. `SUMXMY2` uses editor numeric-text coercion
before squaring differences. All paired functions require loss permission for
explicit unions and sheet spans.

`TTEST` and `FTEST` accept rectangular samples. Following Calc, they ignore text
and blanks, count logicals as 1/0, and accept unequal shapes for independent
samples. Paired `TTEST` requires matching shapes and skips both members when
one is missing, including errors in skipped pairs. `FTEST` returns `#VALUE!`
for an inadequate count or zero variance, and `#NUM!` for an overflowing
variance calculation. Explicit unions and sheet spans require loss permission.

Chi-square tests skip a pair if either cell is blank. They count logicals as
1/0, report selected text as `#VALUE!`, and report zero expected frequencies
as `#DIV/0!`. The shape sets the degrees of freedom. Explicit unions and sheet
spans require loss permission. The calculation scales subnormal squared
differences and subnormal expected literals. Excel rounds subnormal worksheet
cell values to zero. A finite statistic whose probability underflows gives zero.

Z-tests count logicals as 1/0, skip blanks and text in the sample, and count each
occurrence in a reference union. At least two numeric values are required.
Omitting the deviation uses the estimated sample deviation, which must be
positive. A supplied empty or nonpositive deviation gives `#VALUE!`.
Scaling protects the mean and variance from overflow and underflow, and direct
upper-tail calculation retains small probabilities. With a small supplied
deviation, exact signed accumulation retains remainders after strong
cancellation. Samples that exceed the packed array bounds and formulas that
run out of room for the exact calculation use scaled summation.
Direct and absolute named sheet spans stay live as worksheets are inserted
or removed. These samples use `HSTACK` in Excel and ranked retrieval in Calc.
Excel requires a version with three-dimensional `HSTACK` support.

### Calendar and duration formulas

Clock extraction, `DATE` and calendar extraction evaluate each live scalar
once with `LET` (Excel 2021, Microsoft 365 or equivalent). Multi-cell and
whole-axis operands need loss permission. Blanks supply 0, logicals supply
1/0, and empty text and errors propagate. Editors parse locale-dependent text.

Calendar formulas use the ODF epoch 1899-12-30 and Gregorian years 1–9999,
subject to the bounds below. Truncation is toward zero. Other epochs require
omission. `DAYS` and calendar extraction need the default null year.
`DATEDIF`, `DAYS360`, `YEARFRAC`, business-day functions, month shifts and
Calc calendar add-ins also need it for possible text operands. The
[calendar dependency guard](#calendar-and-number-formats) applies to early typed dates.

| Function | Mapping and bounds |
| --- | --- |
| `TIME(hours;minutes;seconds)` | `hours/24 + minutes/1440 + seconds/86400`. Fractional, negative and multi-day inputs avoid wrapping and truncation. |
| `HOUR(value)` | Hours 0–23 from the fractional day, including negative and multi-day serials. ISO fractional seconds stay within their hour. |
| `MINUTE`, `SECOND` | ODF nearest-second rounding (half ties away from zero) with 0–59 results, ISO field precision and large serials. |
| `DATE(year;month;day)` | Truncates fields and rolls months and days across years. Results outside 1582-10-15–9999-12-31 give `#VALUE!`. Years 0–99 use the 1930–2029 default window or an explicit positive null year through 9999. |
| `TODAY()`, `NOW()` | Live local date or date and time. |
| `DAYS(end;start)` | Subtracts scalar serials with fractions. Date text uses Gregorian `DATEVALUE` rules, including when mixed with numbers. Calc can retain time fractions in text. |
| `DATEDIF(start;end;unit)` | Floors serials. Units `d`, `m`, `y`, `md`, `ym`, `yd` ignore case. Gregorian anniversaries roll excess days into the next month. Day counts accept signed 32-bit serials. Reversed dates yield `#VALUE!`. |
| `DAYS360(start;end;method)` | Truncates Gregorian serials and counts days in 30-day months. Omitted or false uses directional U.S. counting with its starting February month-end rule. True uses European counting and caps both days at 30. |
| Calc `ORG.OPENOFFICE.WEEKS`, `MONTHS`, `YEARS` | Truncate scalar start, end and mode. Mode 0 returns signed elapsed whole units. Mode 1 counts Monday, month or year boundaries. Months and years use Gregorian dates. Weeks uses bounded signed 32-bit arithmetic. |
| Calc `ORG.OPENOFFICE.DAYSINMONTH`, `DAYSINYEAR`, `WEEKSINYEAR`, `ISLEAPYEAR` | Truncates one Gregorian serial. Returns month days, year days, ISO weeks in its Gregorian year or a leap-year flag of 1/0. |
| `YEARFRAC(start;end;basis)` | Positive Gregorian interval in either endpoint order. Basis 0 (default) uses U.S. 30/360 with February month-end rules. Bases 1–4 use actual/actual, actual/360, actual/365 and European 30/360. Calc actual/actual uses 366 within one leap year. |
| `NETWORKDAYS(start;end;holidays;workdays)` | Floors Gregorian serials. Counts workdays inclusively and negates reversed intervals. |
| `WORKDAY(start;offset;holidays;workdays)` | Truncates start, offset and holidays. Counts signed workdays from the next day in that direction. Zero returns the start. Start and result are Gregorian. |
| `EDATE(start;months)`, `EOMONTH(start;months)` | Truncate both operands. `EDATE` clips the original day to the destination month. `EOMONTH` returns its last day. Start and result are Gregorian. |
| `YEAR`, `MONTH`, `DAY` | Gregorian components of the floored serial in `DATE`'s result range. Negative serials survive without a fictitious 1900 leap day. |
| `WEEKDAY(date;type)` | Types 1–3 and 11–17. Default type 1 counts Sunday as 1. Empty or invalid types yield `#VALUE!`. |
| `WEEKNUM(date;mode)` | Modes 1, 2, 11–17, 21 and 150. Omitted or empty uses 1. Invalid modes yield `#VALUE!`. Conventional week 1 contains January 1 and the count can reach 54. |
| `ISOWEEKNUM(date)` | ISO weeks, as in `WEEKNUM` modes 21 and 150. |

Calc add-ins accept numeric serials and unzoned ISO dates or timestamps.
Editors coerce other text. Date-difference modes accept logicals.

`NETWORKDAYS` and `WORKDAY` default to Saturday and Sunday weekends. Custom
weeks use seven Sunday-first numeric or logical flags in a constant array,
row or column. Holidays use a numeric scalar, constant array or explicit
range. Ranges skip blanks and text, though Calc can count numeric text in
ODS `WORKDAY`. The `COM.MICROSOFT.NETWORKDAYS.INTL` and `COM.MICROSOFT.WORKDAY.INTL`
aliases take a live weekend code or Monday-first mask before holidays.
`WORKDAY.INTL` floors starts, offsets and holidays. Alias holiday arrays
also accept numeric text, ISO dates and timestamps, and empty strings.
Locale-dependent date text in holiday arrays needs loss permission.

Calendar extraction keeps midnight precision and whole-hour rollover for
ISO dates and date-times separated by a space or `T`. Numeric text keeps its
serial. Week functions floor serials, including out-of-range negative and
large values, and truncate modes. ISO years 0001–9999 use Gregorian rules.
Importers can differ on year ends, mode 150 and extreme serials.

Direct generated date and day-count operands share `LET` within native limits.
Larger expressions keep their scopes. A direct `IF` operand with a scalar
predicate evaluates only the selected calendar branch. Pinned Calc can import
empty text as blank or reject nested `LET`.

### Criteria and lookup formulas

Conditional aggregates take explicit ranges and literal numbers, logicals, numeric
comparisons, empty strings or whole-cell text equality and inequality.
Names and validation helpers need fixed sheets and axes. Single-cell
arrays distinguish numeric, text, logical, blank and error matches.

| Functions | Range and result rules |
| --- | --- |
| `SUMIF`, `AVERAGEIF` | Size the value area from its top-left cell and the criteria range, clipped to the grid. Default to the criteria range. |
| `COUNTIFS`, `SUMIFS`, `AVERAGEIFS`, `COM.MICROSOFT.MINIFS`, `COM.MICROSOFT.MAXIFS` | AND up to 127 pairs over ranges of equal shape. |
| Conditional averages | Skip blanks, text and logicals. Propagate selected errors. No selected number gives `#DIV/0!`. Calc can count logicals. `LET` shares the match mask. |
| `MINIFS`, `MAXIFS` | Skip blanks and text, count logicals as 1/0 and propagate selected errors. No selected number or logical gives zero. |

Text criteria and lookup keys compare whole cells case-insensitively.

| Source mode | Supported text criteria and keys |
| --- | --- |
| Default ODF regex | Escaped punctuation is literal; regex operators require loss permission |
| Literal | Punctuation is literal |
| Wildcard | `*`, `?`, `~*`, `~?`, `~~`; active wildcards require **Microsoft 365** or equivalent `REGEXTEST` support |

Logicals become `TRUE`/`FALSE`. Numbers use editor text conversion. Other
tilde escapes, locale-dependent coercion, dynamic criteria, ordered text
and 3-D criteria ranges for these functions require loss permission.

Database functions keep rectangular database and criteria ranges editable
in literal and wildcard modes. Range operands accept fixed workbook and
worksheet-local names, aliases, authored database range names and named
expressions that return references. Use `OFFSET`, `IF`, `CHOOSE` and `INDEX`
inline or in names. `IF` and `CHOOSE` select reference branches, and `IF`
can also select `NA()`. `INDEX` takes scalar positions and can select among
areas on one worksheet. Computed positions in named `CHOOSE` and `INDEX`
can use cells on a very hidden worksheet. Caller-relative positions support
`NORMDIST`, `NORMINV`, `LEGACY.NORMSDIST`, `LEGACY.NORMSINV`, `LOGNORMDIST`,
`LOGINV`, `EXPONDIST`, `WEIBULL`, `PHI`, `GAUSS`, `ERF`, `ERFC`, `STANDARDIZE`,
`MOD`, `POWER`, `^`, `SQRT`, `LN`, `LOG10`, `LOG`, `ASIN`, `ACOS`, `EXP`,
the corresponding producer aliases, and native scalar formulas. A scalar
`IF` position supports all six comparisons between these computed numbers,
cells or numeric literals. It also supports case-sensitive equality and
inequality between cells. Use `AND`, `OR` and `NOT` with numeric
predicates. `AND` and `OR` also accept direct cell references. `IFNA`
handles `#N/A` in computed positions and predicates.
Long named positions can use shorter caller-sheet addresses to fit the XLSX formula limit.
Relative positions outside the grid return a reference error.

Select fields by number or header text. Criteria have headers and up to
16,384 condition cells. Conditions in each row use AND. Populated rows use OR,
including inserted rows. A header-only range or entirely empty condition area
matches all records.

Numeric reductions use numbers and logicals as 1/0. `DCOUNTA` counts nonblank
cells, including empty formula results. `DCOUNT` and `DCOUNTA` count all
matching records with an omitted field, a scalar index that rounds to zero, or
a repeated database reference. Different names can resolve to the same database
rectangle. Other multi-cell named fields give an argument error. Selected field
errors propagate. An empty numeric selection returns `#DIV/0!` for `DAVERAGE`,
variance and standard deviation. Sample variance and deviation require at least two
values. Sums, products and extrema return zero for an empty numeric selection.
Excel flushes subnormal results to zero. Recalculation uses current
array functions. Naming a complex `OFFSET` range can keep a composed call within
the XLSX formula-length limit.
Regex criteria require loss permission. Calc can lose literal empty text and
embedded line feeds on XLSX import, changing matches and nonblank counts.

`DGET` returns the field's value from exactly one matching record, including
text, logicals and errors. No match or a selected physical blank returns
`#VALUE!`. Multiple matches return `#NUM!`, even when some fields are blank.
Defined expressions can also return the selected value.

`SEARCH` takes scalar needle, text and optional start. Literal mode escapes
live wildcards. Wildcard mode shares the criteria tokens. Regex mode accepts
literals and whole `\Q…\E` quotations. Other regex requires loss permission.
`FIND` searches literal text case-sensitively and counts character positions
from one. Empty needles return `#VALUE!`. Logicals coerce to `1` or `0` in
text arguments. Authored array results apply these rules at each position.
`LEN`, `LEFT`, `RIGHT`, `MID`, `REPLACE`, `FIND` and `SEARCH` request Excel
Compatibility Version 2 so supplementary characters count once. Older Excel
can count them twice.

| Lookup | Qualified arguments and limits |
| --- | --- |
| `MATCH`, `VLOOKUP`, `HLOOKUP` | Exact mode with `0`, `FALSE()`, or an empty final slot over bounded rectangles. `MATCH` takes a row, column or cell. Literal and wildcard settings support live scalar keys. Regex settings support authored patterns and choices among them. |
| Sorted `MATCH`, `VLOOKUP`, `HLOOKUP` | Numeric and logical scalar keys over bounded sorted numeric ranges. `MATCH` truncates literal modes toward zero. Mode `1` and omission use ascending order. Mode `-1` uses descending order. `VLOOKUP` and `HLOOKUP` accept `TRUE()`, nonzero numeric literals, or omission for ascending order. |
| `LOOKUP` | Numeric and logical scalar keys over bounded ascending ranges. Square and tall tables search the first column. Wide tables search the first row. An omitted result uses the opposite edge. An empty third argument supplies a single zero. Explicit result vectors can extend within the sheet. |
| Editable legacy lookup modes | Scalar mode cells, fixed single-cell names and scalar expressions with numeric or logical keys. Modes accept numeric text and Boolean spellings. `MATCH` truncates the mode toward zero. |
| `VLOOKUP`, `HLOOKUP` indexes | Floor live scalar indexes. `LET` checks bounds and the editor coerces numeric text. Multi-cell indexes need loss permission. |
| `COM.MICROSOFT.XMATCH`, `COM.MICROSOFT.XLOOKUP` | Scalar keys and bounded search vectors. Exact and nearest modes support forward, reverse and binary search. Wildcard and regular expression modes support forward and reverse search. Binary search needs sorted keys. |

Lookup tables, search vectors and return ranges accept bounded absolute range
names. Worksheet names shadow workbook names. A sheet-qualified name resolves
on that sheet. `VLOOKUP` and `HLOOKUP` use the table's current dimensions to
check result indexes. `MATCH` needs a row or column after edits. Explicit named
`LOOKUP` results use volatile `OFFSET` to follow changes to the range.
`XMATCH` and `XLOOKUP` accept fixed single-cell names for keys and fallbacks.
A blank key cell searches for empty text. An omitted `XLOOKUP` key searches for blank cells.

Wildcard keys can change after conversion. Regular expression lookup needs an
authored pattern or a choice among authored patterns. Patterns match whole
nonblank cells. Excel needs Microsoft 365 regex functions for pattern matching.
Multi-character Unicode case folds, such as `ß` to `ss`, can differ between
editors. Arbitrary editable regex and unsupported ICU syntax require loss permission.

Numeric and logical keys share a match class. Literal and referenced text
keys compare whole values in exact mode, including simple numeric and logical
input strings. Format-dependent text and locale-specific casing can differ
between editors. Linear nearest searches consider the key's match class and
physical blanks. A later blank can take precedence over the nearest value.
Binary searches skip blanks. Generated searches can scan the vector in binary
mode. Text ordering follows the editor's collation.
Calc 26.8 can miss a present key or return a value outside the nearest-match
bound in a sorted horizontal binary search. In exact and nearest modes,
computed keys use native editor behavior outside the mapped numeric reductions.
For a key cell containing an error, `XLOOKUP` uses zero to decide whether to
keep the key error or use the supplied fallback.

`XLOOKUP` can return a row or column inside an authored array. Its bounded return
area must match the search vector along the lookup axis. A single search cell uses
the vertical axis. Selected logicals become numbers in multi-value array results.
Numeric reductions used as authored array keys can be evaluated more than once.

Legacy exact keys can use a fixed single-cell name. Numbers and logicals share a
match class. Text keys search the input text of nonblank cells, including numbers
and errors. `VLOOKUP` and `HLOOKUP` return selected logicals as numbers.
Standalone results and conditional result branches display selected blanks as
empty text in Excel. Direct type checks and arithmetic can distinguish a
selected blank from a formula returning empty text.
`SUM` returns `#VALUE!` when a direct `LOOKUP` argument returns text.

Sorted text keys in `LOOKUP`, `MATCH`, `VLOOKUP`, and `HLOOKUP` depend on Calc's
application locale and require loss permission. Sorted numeric keys can use
expressions such as `N(A1)`. Whole axes, 3-D areas, named lookup definitions,
editable regex keys and unqualified literal criteria require loss permission.
Calc and OpenFormula disagree when `LOOKUP` extends a single-cell result or
crosses the sheet edge. These extensions require loss permission.

### Defined names and saved results

Names keep workbook or worksheet scope and case-insensitive identity. Use letters,
digits and underscores within 255 characters, excluding native reference and
reserved names. Unprefixed expressions default to OpenFormula. A leading `=` is
optional. Duplicate scoped names fail.

Relative names rebase from an existing sheet and cell. Fixed qualifiers retain
their sheet and omitted qualifiers follow the caller. Reference-form `INDEX`
supports cells, rectangles and whole axes. Guarded `INDEX` and `OFFSET` return
`#REF!` when relative coordinates leave the grid. Relative sheet displacement
and relative 3-D areas are unsupported.

`OFFSET` definitions accept local and workbook names as live anchors, including
forward references. A hidden worksheet may preserve a shadowed workbook name
while keeping authored sheet counts and indices. Ambiguous workbook fallback
from an explicitly qualified sheet and dependencies on omitted anchors require
loss permission to drop the affected definitions.

Caches preserve numeric, Boolean, string, empty and missing states. Rich string
caches require loss permission. Workbooks with formulas request automatic full
recalculation unless Calc's `AutoCalculate` flag selects manual mode. Manual mode
clears load, full and save recalculation requests. The forced formula marker still
sets the cell calculate flag. For `calcext:value-type="error"`, a nonempty scalar
`office:string-value` wins. An empty or absent scalar uses the cell paragraph.
Lossy conversion maps `Err:502`, `Err:504`, `Err:508`–`Err:511` and `Err:522` to
`#VALUE!`, `Err:518` to `#N/A`, and `#ADDIN?`/`#MACRO?` to `#NAME?`, with diagnostics.
Unrecognized error tokens fail under either policy.

## Links, pictures and notes

### Hyperlinks

Whole-cell links preserve URI and internal cell/range/name targets, titles
and supported formatting. Relative URIs rebase to the outer document.
Targets stay unopened. Numeric and formula cells keep values and labels.

Partial or differing anchors can use the first usable target for the cell
with loss permission. Package-member links, self-queries, XML base overrides
and other unmapped targets are omitted with labels preserved. Anchors must
be present, valid and unnested. The simple-link type is optional. Repeats
share ranges, up to 65,530 link records per sheet.

### Pictures

Manifest PNG, JPEG and SVG bytes survive, including recognized unreferenced
members. Validation checks containers and safe SVG roots without decoding
pixels or resolving resources. The first supported alternative wins. SVG
uses Office 2019+ binding and the first later PNG/JPEG fallback if supplied.
Older editors may omit SVG-only pictures.

Sheet frames anchor absolutely. Cell frames anchor to one or two cells.
Explicit endpoints override extents. Repeats shift relative axes and get
distinct IDs. Stack ties follow source order. Names, alt text and inherited
mirrors survive. With loss permission, missing geometry uses raster
dimensions and aspect ratio or omits an SVG-only frame.

Opacity inherits with resets and multiplies pixel alpha from 0 to 100% in 0.001% steps.
PNG/JPEG with physical density and without EXIF retain signed crops at 0.001%
of source size. `fo:clip="auto"` resets. Empty crops fail. SVG, EXIF or missing
density require loss permission to omit crops. Ordered translations and
rotations survive for fixed absolute pictures on LTR sheets. Other anchors,
groups, scaling and shear require loss permission for transforms. External
images, embedded objects and picture links require loss permission. Missing
members and malformed containers fail.

### Shapes and groups

Groups with positive extents preserve nesting, member order, geometry and
metadata for supported drawings. Sheet, fixed-cell and resizing-cell anchors
apply to the whole group. Empty or collapsed groups, group effects and
independent child anchors require loss permission.

Rectangles, circular rounded corners, circles/ellipses and straight lines
stay editable. Center/radius and bounding-box geometry are supported.
Bounds round to EMUs after resolving coordinates, including explicit zero
sizes and negative positions. Shapes share picture anchors and repeats.
Solid or absent fills and strokes retain RGB, opacity and width.
Unqualified default paint needs loss permission. Native circular-corner
guides retain resizing in Excel and can render differently in Calc.

Shape labels keep styled paragraphs, supported script fonts, spaces, tabs,
breaks, alignment and insets. `fo:wrap-option` inherits and resets, including
in empty shapes. Graphic and paragraph styles preserve `style:punctuation-wrap`
for labels and empty text insertion. Cell text, notes and print stories need
loss permission for this policy. Calc can drop text wrapping on save. Automatic
text color needs diagnosed fixed-color fallback. Elliptical corners, text links
and other layout or paint effects require loss permission.

Partial ellipses use editable open arcs, chords or sectors with both angles
explicit in degrees, grads or radians. Missing angles require omission of
the object and its label. Bounds and angles must fit the native geometry.
Distinct endpoints collapsing at 1/60000 degree, or known collapsed bounds,
fail with `UnsupportedInput`. Equal endpoints keep zero sweep.
Native guides keep the ellipse on unequal-axis resize.

Polygons, polylines and SVG paths retain view-box scaling and editable
contours. Paths support relative/absolute moves and lines, cubic and
quadratic curves, smooth reflection and closure. Coordinates with
unrepresentable precision fail. Regular polygons and stars preserve explicit
corner count, concavity and signed sharpness, with vertices quantized to a
2^30-unit axis grid. Degenerate models need loss permission.
Round/bevel/miter joins and butt/round/square caps inherit. Miter limit is
four. Deprecated or unspecified joins need loss permission. Zero view boxes
are omitted with a warning. Native dimensions up to 2,147,483,647 can
represent larger equivalent viewports by scaling. Elliptical path arcs,
mixed open/closed filled paths, empty paths and path groups are unsupported.

Worksheet text boxes share shape text, anchors, paint and shadows. Fixed
dimensions or cell endpoints are required. Active auto-growth falls back to
fixed geometry with a warning. Linked boxes, nested lists or tables, and size
constraints require loss permission. Calc can drop native text-box flags
and empty insertion defaults on save.

Shape text supports horizontal LTR/RTL, Asian vertical (`tb-rl`/`tb`, `tb-lr`)
and sideways flow.
Paragraph direction controls start/end alignment independently of shape
flow. `page` uses the shape or anchor, and uniform vertical paragraphs can
supply an unspecified body orientation. Mixed paragraph orientations
and automatic editing-time direction require loss permission. Cell text,
notes and print stories diagnose unsupported direction. Calc can misrender
Mongolian text and discard native horizontal column direction.

Worksheet shapes retain up to 32 explicit left, center and right tab stops
per paragraph, including inherited lists and explicit resets. The stops
remain editable. Character alignment, leaders and authored default intervals
require loss permission. Editors can space tabs differently beyond the
explicit stops.

Shape text keeps the language of each Latin, East Asian and complex-script
run, including inherited settings and span overrides. An empty insertion
point can store one language. Conflicting insertion languages and language
settings on cells, notes or print stories require loss permission.

Automatic shape line height uses font metrics. Font-independent line
spacing requires loss permission.

Shape text retains explicit pair kerning and local resets. Excel applies
the native setting. Calc can ignore the setting when importing XLSX.

Raster pictures accept standard color mode, 100% gamma, zero brightness,
contrast and channel adjustments, and disabled inversion. Active color
adjustments require loss permission.

Worksheet-level connectors retain straight lines, orthogonal routes of two to
five segments, and open routes of one to four cubic segments that fit a curved
DrawingML preset. Bends match within 0.01 mm and cubic control points within 0.02 mm
per axis. Attachments resolve to matching side midpoints on ordinary rectangles
on the same worksheet.
With loss permission, a single open cubic path outside the presets stays editable
as a freeform without connector routing or endpoint attachments. Other unsupported
routes are omitted with a warning. Unresolved attachments require loss permission
and leave the saved route visible.
Excel can recompute bends after an edit. Tested Calc versions can drop
connector links or the drawing during XLSX import.

Shape, picture and note shadows retain inherited visibility, RGB, opacity
and signed physical offsets. Visible shadows need both offsets and color.
Hidden shadows store no inactive parameters. DrawingML uses EMUs and
1/60000 degree. Legacy notes use Cartesian points and Excel rounds note
opacity to a 16-bit fraction. Resizing keeps the physical offset and note
visibility is independent. Blur is unsupported. Calc can ignore VML shadows.

### Charts

Inline and manifest-declared charts remain editable. Values and series names bind to worksheets,
including sheets declared later. Plots include hidden cells by default and can exclude them.
Worksheet errors stay in their cells and display according to the editor. Chart-local data,
external workbooks, replacement images, 3-D plots and unlisted styles or plot types require
loss permission. An embedded chart can have empty style sections and the workbook generator,
which the workbook application property preserves. Other chart metadata requires loss permission.

#### Plot types and series

- **Bars and columns** require categories and equally sized value ranges. A local automatic plot style
  selects orientation and clustered, stacked or percentage grouping. Percentage grouping takes
  precedence and uses a percent scale. The local value-axis style sets a gap of 0–500% and
  overlap from −100% to 100% of a bar width. The gap defaults to 100%. Out-of-range spacing requires
  loss permission. Gaps represent blanks. Bars use light blue fills and black outlines by default
  and retain series paint for negative values. Rectangular category ranges keep editable label
  levels. Each worksheet value series must use the same direction and match the point count
  along that direction.
- **Areas** use categories at tick marks. Overlapping, stacked and percentage plots keep solid
  fills and outlines. Blanks default to zero. Overlapping areas also accept gaps. Rotated plots,
  gaps in stacks and connecting across blanks require loss permission.
- **Lines and XY scatter** accept unequal range lengths. Lines can use implicit numbered
  categories. Line stacks and percentage lines require explicit `chart:treat-empty-cells="use-zero"`.
  Other blank policies in stacks fall back to zero, and rotated lines keep horizontal categories,
  both with loss permission. Scatter needs numeric axes and separate X and Y ranges. Later series
  can reuse the first X range. Unstacked lines and scatter accept gaps, connections or zero for
  blanks, with gaps the line default and connections the scatter default.
- **Column and line combinations** keep ranges, paint and markers for clustered or stacked columns
  followed by ordinary lines. Series can name the primary value axis. Later lines can use a
  second value axis with its own scaling, ticks, title and format. Its hidden category axis shares
  the primary categories and direction. Clustered columns and lines on one value axis can share
  a live rectangular category range when all series use one direction and match its point count.
  Hierarchical categories with stacked columns or a second value axis, horizontal plots, percentage
  stacks and interleaved combinations require loss permission and omit the chart.
- **Radar** requires categories and equally sized values. Solid outlines, filled-radar paint
  and opacity, and marker and point overrides survive. Category and value directions are
  independent. Blanks follow the gap, zero or span policy. Stacks and axis titles require loss permission.
- **2-D bubbles** need equally sized X, Y and size ranges. Later series can reuse the first domains.
  Blank coordinates and blank or nonpositive sizes omit the bubble. Solid fills and outlines
  survive. Separate categories, data labels, point paint and alternate blank policies require loss permission.
- **Pies and doughnuts** accept optional categories and use gaps for blanks. Pies have one value
  range. Doughnuts have one per ring, including Calc's `chart:circle` series in `chart:ring` plots.
  An automatic plot style sets the hole in whole percentages from 10 to 90. The default is one
  band's width rounded to a whole percent. Defaults below 10% require loss permission. Clockwise
  slices use native order. Omitted direction uses the native default. Counterclockwise slices
  require loss permission and become clockwise. Ring direction controls which series is outside.
  Rotations accept degrees, gradians or radians. Fractional degrees require loss permission and
  round to the nearest degree, clockwise at a tie.

For Cartesian series, solid strokes preserve RGB, width, opacity and no stroke. Bars and columns
also keep solid fill, opacity and no fill. Default strokes are hairlines and connecting lines are blue.
Complex fills and dash patterns require loss permission. Line and scatter markers default to hidden.
Plot, series and point styles can choose named or automatic symbols, and points can hide or recolor
them. Active markers inherit the series stroke color. Sizes use whole points from 2 to 72. Unequal
dimensions, rounding, unsupported glyphs and image markers require loss permission.

Scatter plots and individual line or scatter series honor `chart:lines`. A series flag overrides
the scatter plot setting and graphic stroke visibility. Markers remain independent. Default strokes
and one-interval splines use straight segments. Other plot splines use native smoothing and stepped
interpolation uses straight strokes, both with loss permission. Line-plot visibility flags and
series-local interpolation also require loss permission.

Circular series and points keep solid RGB fills and outlines, opacity, absolute outline width and
explicit no fill or outline. Points inherit unspecified series paint and may carry effective paint,
including series-wide no fill. Automatic slices use workbook theme colors. Repeated points keep
their indices. Styled points beyond the range require loss permission. Slice offsets retain whole
percentages from 0 to 100, including explicit zero overrides. Larger offsets require loss permission.
Calc renders multi-ring offsets on the outer ring.

#### Axes and layout

Cartesian axes retain direction and start, end or numeric crossings. Editors can clip crossings to
the plotted range. Numeric axes preserve independent finite endpoints, including fractional
percentage bounds, with linear or base-10 logarithmic scaling. Missing endpoints remain automatic.
Non-finite endpoints, nonpositive log endpoints, equal or inverted bounds and numeric scaling on
category axes require loss permission. Fixed chart-local number, currency and percentage formats
and live worksheet formatting are supported. Linked formats take precedence over incompatible
fixed formats with loss permission. The plot supplies linked percentage scales. Category and temporal
axis formats require loss permission.

Visible tick labels can sit beside the axis or outside either end of the perpendicular scale, including
on reversed axes. Bars and columns default to hidden labels. `near-axis-other-side` uses the usual side
with loss permission. Alternate positions for hidden labels also require loss permission. Orientation
persists for visible and hidden labels. Whole turns normalize and rotations within ±90° round to
1/60000 degree. Larger rotations use the default with loss permission. Stacked labels keep their
direction and require loss permission for nonzero rotation.

Cartesian axes keep major and minor grid visibility and inward, outward, crossing or absent tick marks.
Local grid strokes preserve solid RGB, width, opacity and no stroke. Dash patterns become solid and
marks on detached labels move to the axis, both with loss permission. Linear numeric axes preserve
fixed major intervals and derive minor spacing from the minor divisor. A divisor with automatic
major spacing and fixed intervals on category or log axes use automatic spacing with loss permission.
Scatter supports major gridlines on both axes.

Automatic layouts ignore cached geometry. A complete manual rectangle inside the chart viewport
maps to native layout. The inner `chart:coordinate-region` takes precedence over the outer
`chart:plot-area`. Partial, incomplete or out-of-viewport rectangles use automatic layout with loss
permission. Four legend positions and drawing anchors are supported.

#### Labels, trendlines and error bars

Data labels can include linked values, categories, series names, legend keys and circular percentages.
Series and points override plot defaults for visibility and plain-text separators. Placement uses
each plot's native options. Value-only and percentage-only labels keep compatible chart-local
formats or source linkage, including point overrides. Labels showing both numbers use default
formats with loss permission when a format was authored.
Plain captions replace automatic labels. Repeated captions and series defaults become editable point
text for the current range. Calc's paired relative offsets of −1 to 1 are preserved. Absolute positions,
rich formatting and dynamic fields require loss permission.

Chart and Cartesian axis titles accept one plain paragraph or a single cell link. Saved link text
is kept as a cache, which Calc can display alone. Multiple linked cells omit the title with loss permission.
Title styling and manual positioning require loss permission.

Scatter and unstacked lines, bars and columns preserve editable linear, polynomial (degree 2–6),
logarithmic, exponential, power and preceding-window moving averages where applicable. Periods run
from 2 to 255 and must be shorter than the series. Solid strokes, applicable forced intercepts,
automatic equation and R² captions, and nonnegative scatter forecast distances are supported.
Other averaging placements, custom or styled equations and legacy regression settings require
loss permission.

Scatter supports X and Y error bars. Unstacked lines, bars and columns support value-axis bars.
Each direction can bind a worksheet vector matching the series axis length. Fixed and percentage
bars use one finite nonnegative magnitude for their enabled directions. Solid strokes and end caps
remain editable. Standard deviation and standard error use the editor's statistic with loss
permission. Asymmetric fixed values, variance, maximum-value margins and plot or series error
settings also require loss permission.

### Notes

Legacy Excel notes retain authors, Unicode rich text, repeated attachments,
physical boxes, visibility, alignment and shadows alongside cell values and
pictures. Dates, initials, ranges, lists, links, unmapped geometry/effects
and multiple notes per cell require loss permission. The first note survives
within that profile.

## Validation and filters

### Validation

Rules apply to filled, blank, repeated and covered cells. Whole, decimal,
date, time and text-length rules support six comparisons, inclusive between,
not-between and prompt-only validation. Plain messages, dropdowns and
stop/warning/information actions are preserved. By default, blanks are allowed
and prompts and errors are hidden. Stored values and caches retain invalid entries.

| Rule | Supported inputs and limits |
| --- | --- |
| Literal bounds | Decimals keep XML spelling. Dates before 1900-03-01 (serial 61) need loss permission. Fractional days and multi-day times survive. The early-calendar guard applies. |
| Literal lists | Used lists get collision-free, very hidden sheets and names. They preserve order, duplicates, empty and formula-like text, punctuation and Unicode. Limit of 1,048,576 items at 32,767 UTF-16 units each. |
| Live lists | One area or supported name, including relative, whole-axis and cross-sheet references. A cell or vector uses an inline range when it fits. Named lists with blanks can bypass Excel membership checks. |
| Live bounds | One cell, supported name or scalar expression. Dates and rolling clock bounds need the default epoch. Date expressions rebase local references and accept either bound order. Excel can store edited January/February 1900 dates as raw numbers. Readers can differ on errors and name edits. Multi-cell, standalone text and array bounds need loss permission. |
| Custom | `is-true-formula` accepts scalar predicates. Zero is false, nonzero numbers are true and errors reject input. Editors coerce text. Blank acceptance is part of the expression, with native `allowBlank` off. Blank-only constraints use a custom rule. Pinned Calc can reject allowed blanks and some caller-sheet names. |

Rectangular lists flatten live values in row order on hidden sheets. Each list
must fit one XLSX column and needs automatic calculation and `TOCOL`. Dropdowns
display projected numbers in General format. Direct caller-sheet rules follow
copies across worksheets when an existing projection covers the destination's
source. Without coverage, the list has no entries. Explicit source sheets stay
fixed. Computed lists can retain their original source sheet on cross-sheet copies.

Computed lists support `OFFSET` when one dimension is fixed at one. `INDEX`,
`IF` and `CHOOSE` can return a cell, vector or caller-relative rectangle.
Selector names are scoped to the sheet carrying the rule. Relative inputs and
`INDEX` positions follow the validated cell. `OFFSET` anchors and one-axis
`INDEX` results can retain editable ranges and aliases.

Each selector list, inline `OFFSET` position or size, and computed projected
`INDEX` position can use one `LET` scope. Relative coordinates on fixed sheets
inside inline `LET` need loss permission. A selected out-of-grid rectangle returns
`#REF!`. Other out-of-grid bindings may need loss permission.

The default base is A1 on the first source sheet. Explicit bases must name
existing cells and sheets. Unqualified areas follow the caller. Names resolve
on the base sheet and use caller coordinates. Undefined names and sheets stay
unresolved. Relative sheet displacement and multi-sheet areas require loss permission.

A list can use a workbook name with a fixed source sheet and column and two
relative row endpoints. The range follows each validated row even on a
different worksheet from the source, including copies on the binding sheet.
Editing or renaming the workbook name keeps the list bound to that name.

Sorting has no effect on a direct one-cell list, so it retains the live native
dropdown. Other sorted dropdowns keep authored order with a warning. Unsupported rules
are omitted with binding diagnostics. Rich messages and macros need loss
permission. UTF-16 limits are 32 for titles, 255 for prompts and numeric
operands, 224 for errors and 8,192 for formulas. Adjacent bindings share
rectangles, including full-grid blank rules. Missing or duplicate IDs, invalid
flags and late definitions fail.

### Filters

Representable database names become defined names. AutoFilter supports one
header-bearing row-oriented rectangle per sheet. Zero-based fields accept
numeric or text comparisons, begins/contains/ends and their negations,
empty/nonempty and text selections. Literal wildcards are escaped.
Fields combine with AND. A field accepts two same-type comparisons or OR text
selections. Selection items override condition attributes.

Cross-column OR, excess clauses, case-sensitive text, regex, ranking, advanced
or copy filtering, deduplication, extra ranges and headerless or column filtering
need loss permission. Unsupported predicates are omitted as a whole. Requested
buttons can survive. Sorting, connections and subtotals have separate diagnostics.
Fields accept text or float/percentage/currency caches. Mixed, temporal,
Boolean, error and merged domains require loss permission.

Row visibility is preserved independently of criteria. Active criteria set
`filterMode`. Hidden rows outside the range and repeated records crossing its
boundary keep manual flags with warnings. Criteria remain editable and their
collation and coercion depend on the reader. Structured tables are outside
the profile.

## Printing and views

### Print layout

Table, master and page layouts inherit within their declaring part. Absolute
same-sheet print unions keep all cells. Native options cover common paper sizes,
orientation, margins (default zero), order, centering, grid, headings, end
comments, first-page numbering and contiguous print titles.

`fo:break-before` and `fo:break-after` inherit, repeat and reset with `auto`.
Adjacent row or column declarations share a full-axis break. Grid edges create
no empty page. Column-flow breaks require loss permission. Excel and the XSD
allow 1,024 breaks per axis. The SDK allows 1,022 row and 1,023 column breaks.
Fitting can suppress breaks. Later style edits leave them fixed.

Editors paginate with integer 10–400% scaling, independent axis fitting or
one-page fitting. Other totals fall back to 100%. First-page and fitting counts
reach 32,767. Rounding or clamping percentages, side-specific layouts, automatic
master sequences and separate print display or graphics policies require loss
permission. Custom dimensions serialize with loss permission. Excel ignores
them and validators disagree.

Headers and footers retain alignment, rich multiline text, first/even variants,
explicit empties and ordinary fallback. Fixed heights include the gap and
reserve body margins even for enabled blank stories. Percentage scaling
adjusts that reservation. Fit-to-page with fixed heights requires loss permission.
Live fields cover page number/count, sheet name, file name/path and unformatted
current date/time. A zero offset keeps the current page live. Other offsets,
fixed, formatted or unrecognized fields and explicit date/time values keep
diagnosed caches. Script-specific fonts fall back to Latin for live names and dates
with loss permission. Fractional sizes, automatic color, images, tables, dynamic
sizing or spacing, borders and backgrounds also require loss permission. Excel
can render lines that Calc clips inside fixed heights. Empty
background-image resets are accepted. Encoded stories allow 255 UTF-16 units.

Empty `PrinterName` and `PrinterSetup`, enabled `AllowPrintJobCancel` and disabled
`PrinterPaperFromSetup` use native defaults. Other values require loss permission.

### Saved views

Views retain active and selected sheets/cells, scrolling, visible-origin freezes,
zoom, preview, and grid, header, zero, outline and tab flags. Explicit views
override workbook defaults. A fixed row height supplies a default view when
needed for Excel. Fixed default heights apply to written rows and empty ranges.
Zoom defaults to 100%, or 60% in preview, and clamps to 10–400% with a warning.
Movable splits retain active-pane scrolling with loss permission. Dynamic fitting
and unmapped settings also require it. Conflicting view and print-zero flags
keep the view and data in lossy mode.

Hidden worksheets retain their cells and references and can be unhidden in the
editor. When an active sheet is hidden, the view opens on the next visible tab
or the preceding visible tab if none follows. Without a saved choice, the view
opens on the first visible tab. An all-hidden workbook requires loss permission
and opens with its first sheet visible.

Tab colors inherit with table styles and preserve explicit RGB, including black.
The older OpenOffice attribute is accepted. Conflicting declarations require
loss permission and keep the standard color.

Configuration flags use unique typed Booleans. Diagnostics name unmapped keys
or registries. `ShowPageBreaks` stores guide visibility on all sheets, independent
of views, preview, manual breaks and scaling. Excel can initialize guides during
pagination queries. Calc drops the hide flag on resave. View-scoped flags
require loss permission.

`GridColor` accepts 24-bit RGB or automatic `-1`, including a view reset. The
shared palette allows 64 grid colors. Visibility, cell RGB and automatic
foregrounds are independent. Other alpha colors require loss permission.

`VisibleAreaLeft/Top/Width/Height` define the embedded cell window on the first
view's sheet. Twip-rounded widths and cached heights account for repeated blanks
and hidden dimensions. RTL mirrors horizontal coordinates from the sheet origin.
Missing or zero dimensions use defaults. Partial cells snap with a warning.
Unknown or out-of-space geometry requires loss permission. Rectangles beyond
worksheet bounds fail.

### Workbook settings

`ScriptConfiguration` keeps workbook (`*doc*`) and sheet `CodeName` independently
of display names. Empty or unassigned identities stay absent. Identifiers have
a 31-unit UTF-16 limit. Incompatible names or case-insensitive collisions warn
and are omitted. Missing sheet bindings, duplicates and malformed scalars fail.
Macro projects are unsupported.

`LinkUpdateMode` stores never-update (0), automatic (2) or application-selected
(3). Forced prompt (1) uses the application policy with loss permission. Links
remain unopened during conversion. Pinned Calc reports application-selected mode
on import regardless of the stored setting.

`ImagePreferredDPI` uses nonpositive integers for disabled resolution. Positive
values require loss permission. Native save defaults disable `EmbedFonts`,
`IsDocumentShared` and `EmbedOnlyUsedFonts` and enable all three script selectors.
Opposite values and embedded font assets require loss permission.
[Editor save settings](properties.md#editor-save-settings) and [package previews](properties.md#package-thumbnails).

`LoadReadonly` keeps the read-only recommendation separately from the modify
verifier, sheet protection and calculation. Nonzero legacy 16-bit
`ModifyPasswordHash` keeps the verifier with reservation name `Unknown`. Zero
omits it. Other forms require loss permission and retain the recommendation.
Cells remain unencrypted.

## Properties

Optional `meta.xml` follows the shared [document-property mappings and limits](properties.md).
Core/application/custom values and saved statistics survive independently of cell values and caches.

## Limits and evidence

Unmapped drawings, charts, objects, parts and extensions require loss permission.
`AllowLossy` reports omitted properties, subtrees and parts. Formula caches and supported
surrounding content survive where described. Invalid input or merges, encryption, unsupported
versions or scalar domains, and target bounds still fail.

See the shared [failure outcomes](memory.md#streams-and-outcomes),
[working sets](memory.md#what-the-library-admits), [delivery checks](qualification.md)
and [reference evidence](conversion-baseline.md#report-separate-evidence-levels).
