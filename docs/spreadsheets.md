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

Supported pictures include digit padding/grouping, optional decimals, ordinary scientific notation,
quoted literals, Gregorian fields, localized month/day names, clock/elapsed fields, AM/PM,
percentage scaling and text placeholders. Native locale tags support be-BY, bg-BG, cs-CZ, da-DK,
de-AT, de-CH, de-DE, de-LI, de-LU, el-GR,
et-EE, fi-FI, fo-FO, fr-029, fr-BE, fr-CA, fr-CD, fr-CH, fr-CI, fr-CM, fr-FR, fr-HT, fr-LU, fr-MA,
fr-MC, fr-ML, fr-RE, fr-SN, he-IL, hr-BA, hr-HR, hu-HU, is-IS, it-CH, it-IT, ja-JP, ko-KR, lt-LT, lv-LV,
mk-MK, nb-NO, nl-BE, nl-NL, nn-NO, pl-PL, pt-BR, pt-PT, ro-MD, ro-RO, ru-MD, ru-RU, sk-SK, sl-SI,
sq-AL, sv-FI, sv-SE, th-TH, tr-TR, uk-UA, zh-CN, zh-HK, zh-MO, zh-SG and zh-TW. Bosnian supports explicit
Cyrillic and Latin scripts in BA. Serbian supports both scripts in BA, ME and RS.
Chinese accepts Hans for CN and SG and Hant for HK, MO and TW.
English supports AU, BZ, CA, GB, HK, IE, IN, JM, MY, NZ, PH, TT, US, ZA and ZW.
South and Southeast Asian tags include bn-BD, bn-IN, gu-IN, hi-IN, id-ID, km-KH, kn-IN, lo-LA,
ml-IN, mr-IN, ms-MY, my-MM, ne-NP, or-IN, pa-IN, ta-IN, te-IN, ur-PK and vi-VN.
Spanish supports es-419 and the fixed regions AR, BO, CL, CO, CR, CU, DO, EC, ES, GT, HN, MX, NI,
PA, PE, PR, PY, SV, US, UY and VE.
Arabic supports AE, BH, DZ, EG, IQ, JO, KW, LB, LY, MA, OM, QA, SA, SY, TN and YE.
`number:rfc-language-tag` takes precedence over the split language, script and country attributes.
Split attributes require language and country, with en-US as the default for a lone `en` or `US`.
In ja-JP date styles, explicit `gengou` fields preserve short and long Japanese era names and
numeric era years, including padding and mixed Gregorian years.
In zh-TW date styles, explicit `ROC` fields preserve Minguo years and era names, including
mixed Gregorian years. A saved date before 1912 with a Minguo year or era field requires
loss permission because editor displays differ.
Thai date styles support Gregorian and Buddhist fields with Western or Thai digits. Mixing
Buddhist and Gregorian years in one style requires diagnosed fallback to Gregorian years.
Arabic and Hebrew date pictures select the Gregorian calendar. Arabic Gregorian dates and
numeric pictures also support explicit short Arabic-Indic transliteration.
Myanmar (`my-MM`) date, currency and number styles support explicit short Burmese
transliteration. Omitted transliteration uses Western digits. Calc can use a different digit
system or render an ODS currency or fraction picture differently on import.
Other calendar and numeral systems require diagnosed fallback.
Editors use recognized tags for date names. On XLSX import, Calc uses its profile locale for
bs-Cyrl-BA, es-419, es-CU, es-US, fr-029, fr-CD, fr-CM, fr-HT, fr-MA, fr-RE, hr-BA, ru-MD and both Serbian
scripts in BA.
Month and weekday names, digit grouping, separators and AM/PM captions can vary by editor and region.
Omitted decimal precision uses native General, whose display can
differ from the source editor's default. Other locales, automatic ordering, engineering intervals,
conditional/colored formats and implicit currency symbols require diagnosed fallback.
Number formats support 30 digit or decimal positions, seven fractional second digits,
255 characters per code and 200 distinct custom codes per workbook. The workbook limit
uses the lower end of Excel's documented range across language versions.
[Excel number formats](https://support.microsoft.com/en-us/excel/get-started/available-number-formats-in-excel)

Fraction number styles retain fixed denominators 1–32,768 or explicit variable maxima 9, 99, 999,
up to 30 all-nine digits. Numerator/denominator alignment, integer padding and grouping remain
independent. Missing `min-integer-digits` selects an improper fraction; explicit zero keeps an
optional whole part. Unbounded/other maxima and padding wider than the maximum require loss
permission. Wider fixed-denominator padding is omitted with a warning. Pictures round the display
without changing numbers, formula caches or source units. Excel has additional improper-fraction
display limits; other readers can ignore large maxima or source style scope.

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
| Borders | Solid/dotted/dashed/double, 0.75/1.5/2.25 pt with 0.01-pt conversion tolerance; zero removes a line |
| Style tables | Named styles ≤255 UTF-16 units; at most 65,490 distinct cell formats |
| Physical lengths | pt, pc, in, cm, mm; row height ≤409 pt; column width ≤255 native units |

Border shorthands must supply width/style/RGB; other widths require a warning before quantization.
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
RGB continues to inherit while automatic color is active; an authored `false` restores that RGB,
or black when none is bound. This applies to cell fonts, rich spans, notes and conditional colors.
The flattened native styles do not retain dormant RGB for future style edits. Automatic color is
system dependent; adaptive dark-background printing and general Excel behavior are unqualified.

Row-height/optimal-sizing flags and cached heights map without measuring text. An explicit default
sizing flag without a cached height uses 15 pt. Column widths use 96-DPI Arial 10 Normal metrics,
a 7-pixel maximum digit width and 1/256-character quantization. Other Normal fonts require diagnosed
approximation; automatic/relative sizing is unsupported. The fallback style is
Arial 10, General; supported source defaults override it. Native consumers handle fitting and layout.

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

OpenFormula prefixes resolve by namespace URI. Token translation preserves operator grouping,
literal strings/quotes, relative/absolute A1 axes, quoted/cross-sheet/3D references and whole axes.
Separators, unions and intersections map to XLSX syntax. Repeated records repeat authored formulas;
they are not copy/fill operations that rewrite addresses. The converter never evaluates a formula.
Normal finite literals use exact binary64 arithmetic when Excel's numeric parser would
change their value. Supported constant arrays reconstruct affected entries in place and
retain the types and positions of the other entries. Array entries must fit the native
literal magnitude bound. Consumers such as Excel may flush subnormal values to zero.

Scalar worksheet comparisons accept single cells, literals, supported arithmetic and
concatenation. With default calendar settings they also accept `INDEX` over one worksheet
reference. `IF`, `CHOOSE`, `IFERROR` and `IFNA` can select these operands, including blank
cell references. Booleans compare as zero or one. Numeric comparisons preserve Calc's tolerance
for nearly equal values and keep distinct representable integers exact. Text equality defaults
to case-sensitive. An explicit false flag uses the editor's case-insensitive comparison. Text
ordering depends on the editor and locale. An explicit true flag requires diagnosed loss for
ordered text and equality outside the scalar profile. Evaluated operands propagate errors in
evaluation order. When both operands select error cells, the right cell's error takes precedence.
A single-cell array can share comparisons in logical formulas and in IFs whose results are all
Boolean or all numeric or text. Long logical formulas can share `INDEX` position decoding
while preserving lazy branches and nested error handlers selected by scalar `IF` or `CHOOSE`.
An IF with both Boolean and other results can share repeated comparisons of one pair in its condition.
Long chains of single-cell `IF` tests can use a single-cell array formula to fit the XLSX limit.

| Group | Names |
| --- | --- |
| Aggregation | SUM, AVERAGE, AVERAGEA, MIN, MINA, MAX, MAXA, COUNT, COUNTA, COUNTBLANK, PRODUCT, SUMSQ, SUMPRODUCT, SUBTOTAL |
| Sample statistics | GEOMEAN, HARMEAN, TRIMMEAN, MEDIAN, SMALL, LARGE, PERCENTILE, QUARTILE, RANK, PERCENTRANK, STDEV, STDEVP, STDEVA, STDEVPA, VAR, VARP, VARA, VARPA, AVEDEV, DEVSQ, SKEW, SKEWP, KURT |
| Paired statistics | CORREL, PEARSON, COVAR, SLOPE, INTERCEPT, RSQ, FORECAST, STEYX, SUMX2MY2, SUMX2PY2, SUMXMY2 |
| Arithmetic | ABS, SQRT, POWER, MOD, QUOTIENT, INT, TRUNC, ROUND, ROUNDUP, ROUNDDOWN, MROUND, CEILING, FLOOR, EVEN, ODD, SIGN, EXP, LN, LOG, LOG10, DELTA, GESTEP |
| Angles | SIN, COS, TAN, COT, CSC, SEC, ASIN, ACOS, ATAN, ATAN2, ACOT, PI, DEGREES, RADIANS |
| Combinatorics | FACT, FACTDOUBLE, COMBIN, COMBINA, MULTINOMIAL, PERMUT, PERMUTATIONA |
| Finance | CUMIPMT, CUMPRINC, DB, DDB, EFFECT, FV, FVSCHEDULE, IPMT, IRR, ISPMT, MIRR, NOMINAL, NPER, NPV, PDURATION, PMT, PPMT, PV, RATE, RRI, SLN, SYD, VDB, XIRR, XNPV |
| Hyperbolic | SINH, COSH, TANH, ASINH, ACOSH, ATANH, ACOTH, COTH, SECH, CSCH |
| Logic/types | AND, OR, NOT, TRUE, FALSE, IF, IFS, SWITCH, IFERROR, IFNA, TYPE, ERROR.TYPE, ISERROR, ISERR, ISNA, ISNUMBER, ISTEXT, ISLOGICAL, ISBLANK, ISNONTEXT, ISFORMULA, ISREF, ISEVEN, ISODD, N, T, NA |
| Text/references | LEN, LEFT, RIGHT, MID, LOWER, UPPER, TRIM, CLEAN, CONCATENATE, EXACT, REPLACE, REPT, SUBSTITUTE, FIND, SEARCH, UNICHAR, UNICODE, NUMBERVALUE, ROW, COLUMN, ROWS, COLUMNS, INDEX, CHOOSE |
| Criteria/lookups | COUNTIF, SUMIF, AVERAGEIF, COUNTIFS, SUMIFS, AVERAGEIFS, MINIFS, MAXIFS, MATCH, VLOOKUP, HLOOKUP, XMATCH, XLOOKUP. See the restricted modes below. |
| Dates/durations | DATE, DATEDIF, DATEVALUE, TODAY, NOW, DAYS, DAYS360, YEARFRAC, EDATE, EOMONTH, YEAR, MONTH, DAY, WEEKDAY, WEEKNUM, ISOWEEKNUM, NETWORKDAYS, WORKDAY, TIME, TIMEVALUE, HOUR, MINUTE, SECOND |

`COM.MICROSOFT.IFS` and `COM.MICROSOFT.SWITCH` preserve ordered scalar branches as native
formulas. IFS supports up to 127 pairs. SWITCH supports up to 126 pairs and an optional default.
An omitted IFS condition means false. Other omitted arguments and explicit unreduced ranges
require loss permission. Recalculation uses the consumer's coercion and error rules.

`NUMBERVALUE` keeps the text and both separators editable. It follows Calc's treatment of
omitted separators, grouping characters before the decimal point, XML whitespace and trailing
percent signs. Excel requires Microsoft 365 with its text and regex functions. Excel can
round subnormal results to zero or return `#VALUE!` and can round large values to 15 significant digits.

`DATEVALUE` keeps scalar dates and date-times editable with the default epoch. It applies the
workbook's two-digit year window to short numeric and month-name dates. `TIMEVALUE` keeps scalar
clock text and date-times editable with the default date settings. Excel requires Microsoft 365
regex functions. Excel and Calc can accept different local date spellings.

`IFNA` keeps a live scalar fallback for `#N/A` and propagates other errors. Both arguments
are required. Direct area arguments require loss permission.

With default calendar settings, direct worksheet `INDEX`, `ABS` and scalar arithmetic
can use live selectors over one worksheet reference. Scalar uses intersect the selection
at the caller. A complete `INDEX` argument to `SUM` consumes the whole selected range,
counts logical cells, ignores text and preserves column-order errors.
An omitted pair of positions defaults to zero on both axes, retaining the whole reference.
Selector arithmetic with `+`, `-`, `*`, `/` and `%` over single cells and literals coerces
numeric, logical, ISO date and clock text before calculating. `INDEX` checks signed position
limits after rounding toward zero. Worksheet comparisons preserve Calc's approximate
rounding for numbers and ordinary decimal text. Other `INDEX` consumers can select a
different position in Excel for decimal text very close to an integer.

### Finance

`FV`, `PV` and `PMT` keep scalar rates, period counts, amounts and payment timing
editable. An omitted balance or timing uses zero. Nonzero timing means payment at
the start of the period. The shared formula preserves precision near zero rates.
`PMT` requires a positive period count. Undefined powers and unrepresentable results
return `#NUM!`. Direct multi-cell areas and reference operators require loss permission.

Scalar annuity, rate, growth and depreciation formulas accept `INDEX` over
one worksheet range. In worksheet cells with the default calendar settings,
scalar positions can be live or omitted. If a position selects a row, column or full
range, the formula uses Calc's scalar intersection rules. The generated
single-cell array formula keeps the selectors and the selected cell editable.
Multi-area selection requires loss permission.

`IPMT` and `PPMT` keep the interest and principal portions of a payment editable.
They use the same cash-flow and timing rules and accept fractional periods from 1
through the final payment. An out-of-range period returns `#VALUE!`. The
calculation preserves small interest and principal amounts in long schedules.

`ISPMT` computes interest for an equal-principal repayment schedule. Period
zero uses the full principal, and fractional and signed periods are allowed.
A zero total period count returns `#NUM!`. Binary scaling protects the result
from intermediate overflow or underflow. Excel rounds subnormal results to zero.

`SLN` and `SYD` keep depreciation inputs editable, including signed and
fractional lives and periods. A zero life gives `#DIV/0!` in `SLN`.
`SYD` gives `#NUM!` for lives 0 and −1. Both use binary scaling to preserve
finite results when an intermediate difference or product exceeds the numeric range.
In scalar formulas, worksheet ranges intersect at the caller's row for a column,
at the caller's column for a row, or at both coordinates for a foreign-sheet rectangle.
This includes whole rows and columns and applies before arithmetic and numeric coercion.
A missed intersection gives `#VALUE!`.
Both accept worksheet rectangles and live `INDEX` slices as complete inputs
in `SUMPRODUCT` and paired statistics, including with `IFERROR` or `ISERROR`.
Arithmetic within these reductions accepts worksheet rectangles, live `INDEX` slices,
single cells, numeric and error literals, and the operators `+`, `-`, `*`, `/` and `%`.
A live selection can switch between a cell and a range. Unequal non-singleton
axes in arithmetic are cropped to their overlap. Excel can reject extreme
numeric text such as `1E308`.
Expanded formulas must fit the XLSX formula limit.
Within each depreciation calculation, singleton axes broadcast and positions beyond shorter
non-singleton axes give `#VALUE!`. The reduced operands must match in shape.
Other array consumers of live finance slices require loss permission.

`DB` rounds the annual rate to three decimals and allows lives through 1,200.
The first year defaults to 12 months. `DDB` accepts fractional periods within
the useful life, defaults the factor to 2 and respects the salvage floor.
An empty optional argument in either function returns `#VALUE!`.

`VDB` supports fractional lives and interval boundaries, including negative
salvage. The optional factor defaults to 2 and straight-line switching defaults
to enabled. The generated single-cell array formula uses a bounded switch
search and calculates small interval amounts directly.

`CUMIPMT` and `CUMPRINC` sum over an inclusive range of payments. Both bounds
use Calc’s approximate floor before validation. The rate and present value
must be positive, and timing must be `0` or `1`. An empty timing argument
returns `#VALUE!`. A blank timing cell supplies zero. Recalculation uses a
closed form independent of the number of payments in the range.

`FVSCHEDULE` compounds a principal using a scalar rate, constant array, worksheet
area, intersection, or `INDEX` selection. Arrays and areas ignore text, use logical
values as one or zero, and return `#VALUE!` for an error entry. Scalar rates use
numeric coercion and propagate errors. Recalculation retains small aggregate growth
and avoids overflow or underflow in the intermediate product. Bare named schedules,
unreduced computed areas, and unions require loss permission.

`EFFECT` and `NOMINAL` convert scalar nominal and effective rates. The original
period count must be at least one and then uses Calc’s approximate floor.
`EFFECT` accepts a zero rate. `NOMINAL` requires a positive rate and returns
`#VALUE!` at zero. Both preserve small rates and avoid cancellation with large
period counts.

`RRI` requires a positive period count and a nonzero starting value. An ending
value of zero gives −100%. An opposite-sign balance ratio requires a whole
reciprocal period count. `PDURATION` requires positive inputs and can return
negative durations when the value falls. Both keep small changes and avoid forming
extreme balance ratios directly. Excel rounds subnormal results to zero.

`NPER` solves for the period count with the same scalar input rules and payment timing.
It retains precision near zero rates and when cash-flow terms nearly cancel. Equal and
opposite balances return zero periods. Undefined real growth ratios return `#NUM!`.

`RATE` keeps the same scalar cash flows and timing editable. The guess can select among
multiple roots. An omitted guess starts at 10% and enables retries. An empty argument or
blank guess cell starts at zero. Cash-flow scaling preserves small schedules. Nonpositive
period counts return `#VALUE!`. Undefined rates and non-convergence return `#NUM!`.
Excel recalculation uses `REDUCE` and `LAMBDA`. The pinned Calc build uses its native
`RATE` for iteration. Calls nested in functions that combine `LET` scopes, such as
`FV` and `IF`, require loss permission.

`IRR` visits cash flows by column, skipping blanks and text. Worksheet areas, named
sequences and `INDEX` selections up to 1,048,576 cells remain live. The starting guess
selects the root when several exist. Recalculation uses `LET`, `SEQUENCE` and `FILTER`
for up to 20 Newton steps, with `#NUM!` for non-convergence. A named one-cell input
returns `#VALUE!`. A saved Calc `Err:523` cache maps to `#NUM!` with loss permission.
Multi-sheet areas and unions require loss permission.

`MIRR` uses `IRR`'s payment order and also accepts arithmetic on literal arrays.
Numeric zero and logicals use one period. Both rates remain editable.
Payment errors propagate, missing signs produce `#VALUE!`, and undefined
discount factors or fractional powers of negative ratios produce `#NUM!`.
Conditional and computed worksheet areas require loss permission.

`XIRR` pairs payments and dates in row order on a 365-day basis, with the same date
truncation as `XNPV`. The guess selects among possible roots and defaults to 10% when
omitted or empty text. A blank cell used as the guess counts as zero. A schedule requires
at least one positive and one negative payment. Invalid schedules and non-convergence
return `#VALUE!`. Excel recalculation uses `REDUCE` and `LAMBDA` to try the guess and
Calc's restart grid. The pinned Calc build uses its native `XIRR`. Nested `XIRR` calls,
multi-sheet areas and unions require loss permission.

`NPV` discounts from period one. Worksheet areas are visited by row, skipping blanks and
text. Numbers and logicals each use one period, including zero and false. Constant
matrices use Calc's column order and require numeric or logical entries. A missing scalar
payment counts as zero. Scalar text returns `#VALUE!`.

Named areas and `INDEX` selections from an explicit worksheet area stay live for cash-flow
areas of up to 1,048,576 cells. Larger explicit areas, multi-sheet areas, unions and
implicit intersection of computed areas require loss permission. Recalculation uses
`LET`, `SEQUENCE`, `FILTER` and `HSTACK`.

`XNPV` takes a scalar rate and pairs at least two cash flows and dates in row order.
The sequences may have different shapes with equal entry counts. Calc truncates fractional
dates and discounts from the first date on a 365-day basis. Sequence text and blanks count
as zero, and logicals count as 1 or 0. Rate errors propagate. Invalid schedules and
unrepresentable discount factors produce `#VALUE!`. Recalculation uses `LET` and `SEQUENCE`.
Multi-sheet areas and unions require loss permission.

### Scalar and text functions

`ERROR.TYPE` preserves live scalar classification of the seven standard spreadsheet errors.
`TYPE` classifies evaluated numbers, text, logical values, errors and arrays. It returns
1, 2, 4, 16 or 64. Scalar range inputs use worksheet intersection and return `#VALUE!`
when they miss. Reference unions and ranges across multiple worksheets require loss permission.
Non-errors return `#N/A`. Explicit multi-cell areas, reference unions and Calc's internal
`ORG.OPENOFFICE.ERRORTYPE` require loss permission.

`N` keeps numbers, maps logicals to 1 or 0, and returns zero for text and blanks. `T` keeps
text and returns an empty string for numbers, logicals and blanks. Both propagate errors.
Explicit multi-cell areas and reference operators in their scalar arguments require loss permission.

`BITAND`, `BITOR`, `BITXOR`, `BITLSHIFT` and `BITRSHIFT` preserve live scalar computations.
Operands round down as in Calc. Masks and values to shift must be unsigned 48-bit integers
after rounding. Negative shift counts reverse direction, and wide right shifts clear the value.
Left shifts use power-of-two scaling up to the editor's numeric limit. Recalculation requires
a `LET`-capable consumer. Explicit unreduced ranges require loss permission.

`ACOT`, `DEGREES` and `RADIANS` each take one scalar argument. `ACOT` returns the principal
angle in radians. Explicit unreduced ranges require loss permission.

`COT`, `CSC` and `SEC` take one scalar argument in radians and require `LET`. They reduce the
angle before recalculation to retain precision near poles. Magnitudes above 2⁶⁴ return
`#VALUE!`. `COT` and `CSC` return `#NUM!` at zero. Excel flushes subnormal inputs to zero.
Expanded expressions are subject to the formula length limit.

`DELTA` tests numeric equality and `GESTEP` tests whether a value meets a numeric threshold.
An omitted or empty-text second operand uses zero. Recalculation requires `LET`.

`EVEN` and `ODD` round away from zero with Calc's near-integer approximation. They accept
numeric and logical text and use zero for blank references. `ISEVEN` and `ISODD` accept numbers
and logicals and return an error for text or a blank reference. All four take one scalar argument,
propagate operand errors and require `LET`. In scalar worksheet formulas with default calendar
settings, `INDEX` positions can read live cells or calculations over one worksheet range. A zero
position selects a row, column or range and the parity function reads its caller intersection.

`QUOTIENT` uses Calc's near-integer approximation before truncating toward zero. `MROUND` uses
Calc's rounding to a multiple, including opposite signs and decimal midpoints. Both functions
take two scalar operands. Blank cells use zero. Formula-produced empty text and overflow return
`#VALUE!`. With valid operands, a zero divisor gives `#VALUE!` in `QUOTIENT` and zero in `MROUND`.
Recalculation requires `LET` and uses the consumer's numeric limits. If both operands fail,
Calc's XLSX importer can change error precedence when `IF` or `CHOOSE` selects a cell reference.
Explicit unreduced ranges require loss permission.

`MOD` uses Calc's approximate floor and subtraction. The remainder follows the
divisor's sign, a zero divisor gives `#DIV/0!`, and a non-finite or out-of-range
result gives `#VALUE!`. Blank cells and explicitly empty arguments supply zero.
The live mapping requires `LET` and retains worksheet intersection and element-wise
`SUMPRODUCT` calculations. Recalculation uses the consumer's numeric limits.

`CEILING` and `FLOOR` use the OpenFormula sign constraint. Omitted significance uses a unit
step. With valid operands, an explicit zero significance returns zero. The optional mode changes the rounding
direction for negative values. Calc's `COM.MICROSOFT` variants retain their separate rules.
`CEILING.MATH` and `FLOOR.MATH` ignore the significance sign and allow mode.
`CEILING.PRECISE`, `FLOOR.PRECISE` and `ISO.CEILING` use absolute significance and
mathematical direction. The legacy two-argument variants accept positive significance for a
negative value. Legacy `FLOOR` returns `#VALUE!` for zero significance with a nonzero value.
All variants use Calc's near-integer approximation and require a `LET`-capable consumer.
Sign checks use the operand signs even when their product would underflow in Calc.
Explicit unreduced ranges require loss permission.

`SQRT`, `LN`, `LOG10`, `LOG`, `ASIN`, `ACOS` and `EXP` use Calc-style numeric
coercion. Blank cells and empty literal cells supply zero. Formula-produced empty
text produces `#VALUE!`. Negative square roots, nonpositive logarithm inputs and
invalid logarithm bases produce `#VALUE!`. A one-argument `LOG` uses base ten.
In a two-argument `LOG`, an empty argument supplies zero. These mappings require
`LET` and retain worksheet intersection and element-wise `SUMPRODUCT` calculations.

Scalar `POWER` and `^` use Calc-style coercion. A zero base with a zero exponent
returns one. A negative base accepts integer exponents and approximate reciprocals
of odd integers. The mapping preserves operator grouping. It uses `LET` when
recalculation needs the scalar rules. Very small results follow Calc's ungrouped
evaluation, which can return `#NUM!` where Calc groups adjacent formulas and
produces a number. In matrix calculations, singleton axes broadcast and other
axes use the shorter extent. Cropping requires `TAKE`. With a negative base,
two matrix operands require an integer exponent. A single matrix can also
take odd roots. Calc's matrix coercion and error rules apply. Precision near
numeric limits and results below the normal range depend on the consumer.

`FACT` and `FACTDOUBLE` take one scalar argument and use a `LET`-capable consumer.
They preserve Calc's rounding near integers. Rounded arguments above 170 and
300, respectively, return `#VALUE!`. `FACT` also returns this error for negative inputs.
Explicit unreduced ranges require loss permission.

`PERMUTATIONA` rounds both operands down with Calc's near-integer policy. Negative inputs
return `#VALUE!` and zero selections return one. In supported matrix contexts, including
`SUMPRODUCT` and paired statistics, singleton axes broadcast and missing positions in unequal
operands return `#VALUE!`. Recalculation requires `LET`, plus `SEQUENCE` for unequal arrays.

`COMBIN`, `COMBINA` and `PERMUT` use the same scalar rounding. Calc rejects selecting more
items than supplied, including for `COMBINA`. `COMBINA(0;0)` returns zero. Recalculation
requires a consumer with `LET` and `SEQUENCE`.

Matrix `PERMUT` in `SUMPRODUCT` and paired statistics uses the same array shape rules as
`PERMUTATIONA`. It multiplies the selected factors in Calc order and returns `#NUM!` on
overflow. Direct `PERMUT` operands in `SUMPRODUCT` or a paired statistic share the
factor calculation. An argument that multiplies live `PERMUT` calls can also share
that calculation. Multiplication keeps the authored grouping, input errors and the
overlap of unequal non-singleton axes. In products of three or more calls, `INDEX` can supply
a live cell, row, column or full range using an explicit rectangle and in-range integer literals.
Recalculation requires `VSTACK`, `HSTACK` and `TAKE`. Translated formulas must fit the XLSX length limit.

`MULTINOMIAL` keeps scalar operands, rectangular ranges and constant arrays live. It preserves
Calc's first-operand signed 32-bit coercion and later-operand rounding. Recalculation requires
Excel with `LAMBDA`, `REDUCE`, `HSTACK` and `SEQUENCE`. Explicit reference unions and
three-dimensional ranges require loss permission.

Hyperbolic functions take one scalar argument. `COTH`, `SECH` and `CSCH` use reciprocal
`TANH`, `COSH` and `SINH`, respectively, in a `LET`-capable consumer. `COTH` and `CSCH`
return a numeric error at zero. Editor precision, coercion and domain errors apply.
Explicit unreduced ranges require loss permission. Excel treats subnormal inputs and
results as zero.
[Excel floating-point limits](https://learn.microsoft.com/en-us/troubleshoot/microsoft-365-apps/excel/floating-point-arithmetic-inaccurate-result).

Calc's `COM.MICROSOFT.TEXTJOIN` maps to native `TEXTJOIN` with a scalar skip-empty flag and
up to 252 text arguments. Delimiters and text may come from rectangular ranges. Reference
unions and three-dimensional ranges require loss permission. Recalculation follows the
consumer's text coercion and result-length limits.

Calc's `COM.MICROSOFT.CONCAT` keeps scalar inputs and rectangular ranges live. Range order is
row by row. Omitted operands contribute empty text. Calls above Excel's 253-argument limit use a
nested prefix. Recalculation uses the consumer's text coercion and result-length limits.

`CONCATENATE` retains native argument ordering and shares one `LET` scope for generated
scalar operands such as `UNICHAR`.

`CLEAN` removes Unicode control and unassigned characters from one scalar operand. Blank
references become empty text, logicals become `1` or `0`, and errors propagate. Recalculation
requires `LET` and a consumer with Unicode regex replacement, such as Microsoft 365 Excel
or Calc. Unicode assignments and decimal separators follow the recalculating consumer.

`UNICHAR` converts one scalar number to text, including NUL, Unicode noncharacters and
isolated UTF-16 surrogates. Excel uses `REGEXREPLACE` for NUL and noncharacters.
`UNICODE` reads the first code point of scalar text, including isolated surrogates.
Logicals use `1` and `0` as in Calc. Normal finite numbers use Calc's leading-digit
rounding through a shared hidden lookup worksheet. Subnormals use the consumer's decoder.
`CLEAN` and `UNICHAR` can read a live `INDEX` selection in a scalar worksheet formula with
default calendar settings. Zero positions use the caller intersection. An explicit area operand
without a scalar selector requires loss permission.

`ISFORMULA` tests whether a referenced cell contains a formula, even when its result is an
error. It accepts single-cell references, including supported names and reference expressions.
Value expressions and invalid selections return false. Scalar `IF`, `IFERROR`, `IFNA` and
`CHOOSE` preserve the selected cell through nested branches, including omitted `IF` branches
and live `INDEX` selections over named ranges. Explicit multi-cell predicate operands and reference
operators require loss permission. `ISREF` tests reference identity, including ranges and unions.
Both predicates accept live `INDEX` positions over an explicit worksheet reference in scalar
worksheet formulas with default calendar settings. `ISFORMULA` uses the caller intersection
for zero positions. `ISREF` checks selection geometry even if a selected cell contains an error.

`SUMPRODUCT` evaluates each computed argument once and sums corresponding products. Arguments must have
matching row and column counts; mismatches give `#VALUE!`. Logicals contribute 1/0; blanks and text,
including numeric text, contribute zero. Errors propagate, including when another factor is zero.
When an operand contains a live depreciation slice, text skips the entire position, including cell errors there.
Arithmetic and comparisons retain array evaluation and scalar broadcasting within each argument.
Calls support up to 255 arguments within the XLSX formula limits. Wide calls use direct
literals and references, with separate `LET` scopes if computed operands exceed one scope's
capacity. Pinned Calc can still reject nested native `LET` scopes in compound formulas.

`SUBTOTAL` accepts literal codes 1–11 and 101–111 with explicit same-sheet references per
argument. Both groups exclude mapped filter-hidden rows and nested subtotals. Codes 101–111
also exclude manually hidden rows. Codes 1–11 require loss permission when a referenced row
is manually hidden inside an AutoFilter range, or filter-hidden outside its mapped range. XLSX
stores one row-hidden flag, and importers can lose the distinction. Lossy conversion omits the
affected formula and retains its saved value.

### Statistical formulas

Excel normally ignores referenced blanks, text and logicals in numeric aggregations. Direct
logicals and numeric text coerce, and errors propagate. The listed functions ending in A count
referenced and literal text as zero and logicals as 1/0, omitting empty cells. Selectors marked
scalar require loss permission for direct areas or unions.

| Formulas | Sample and selector rules |
| --- | --- |
| MEDIAN | At least one nonempty argument. Takes the middle value or averages the middle pair. Empty numeric samples give `#NUM!`. |
| SMALL, LARGE | Two nonempty arguments. A scalar rank rounds down for SMALL and away from zero for LARGE before validation. Invalid ranks or empty numeric samples give `#NUM!`. Scalar reductions such as `SUM(area)` can supply the rank. |
| PERCENTILE, QUARTILE | Ranges, reference unions and rectangular constants. Inclusive and exclusive `COM.MICROSOFT.*.INC` and `*.EXC` variants. Quartile indices round down before validation. Selectors are scalar. |
| RANK and `COM.MICROSOFT.RANK.{EQ,AVG}` | Ranges, unions and rectangular constants. Omitted or zero order is descending. Nonzero order is ascending. RANK and RANK.EQ use the first tied rank. RANK.AVG averages tied ranks. Value and order are scalar. Direct sample text stays text. |
| PERCENTRANK and `COM.MICROSOFT.PERCENTRANK.{INC,EXC}` | Ranges, rectangular constants and unions of separate areas. Scalar value and precision. A `LET` formula rounds to three significant digits by default. A supplied precision rounds down and must be at least one. Interpolates between distinct neighbors, uses the first exact tie and returns 1 for a singleton match. Three-dimensional samples and embedded unions require loss permission. |
| GEOMEAN, HARMEAN | Ranges, rectangular constants and explicit unions via `LET`. GEOMEAN accepts nonnegative samples and returns zero if any sample is zero. HARMEAN requires positive samples and scales reciprocals to avoid overflow. Direct text gives `#VALUE!`. Both require at least one number and check sample errors before the domain. Three-dimensional samples and embedded unions require loss permission. |
| TRIMMEAN | Ranges, rectangular constants, unions and contiguous sheet spans. Removes the same number from each end. The scalar cutoff must be at least zero and below one. A live cutoff uses `LET` to check that bound before evaluating the sample. Cross-sheet unions are stacked with `TOCOL` and `VSTACK`. Stacks over the XLSX row limit and three-dimensional union members require loss permission. |
| STDEV, VAR, STDEVP, VARP | Nonempty arguments. Sample variants use `n-1` with at least two numbers. Population variants use `n` with at least one and return zero for a singleton. |
| AVEDEV, DEVSQ | Mean absolute deviation from the mean and sum of squared deviations. Same sample and coercion rules as the population variants, with zero for a singleton. |
| STDEVA, STDEVPA, VARA, VARPA, AVERAGEA, MINA, MAXA | Ranges, rectangular constants and reference unions. Include text and logicals as described above. |
| SKEW, SKEWP, KURT | At least three numbers for sample/population skewness and four for adjusted excess kurtosis. SKEWP maps to `SKEW.P`. Excel returns `#DIV/0!` for inadequate counts or zero spread. |

Calc can include referenced logicals, reject direct numeric text, return zero for empty deviation
ranges and give `#VALUE!` for invalid SMALL/LARGE ranks. Editors can differ on errors for empty
samples or zero spread. Excel can round large midpoints, overflow on finite results and flush
subnormals. Calc can lose precision on closely spaced large values. Conversion retains the
saved cache independently of editor error imports and cache precision.

Paired ranges must match in both dimensions. `CORREL` and `PEARSON` calculate correlation,
`COVAR` population covariance, and `SLOPE`, `INTERCEPT`, `RSQ`, `FORECAST` and `STEYX` regression
results. FORECAST requires a scalar prediction input. These reductions skip text/blank pairs in
live depreciation slices and include logicals as 1/0. Shape mismatches, empty samples and fewer
than three STEYX pairs give `#VALUE!`. Ordinary ranges follow native Excel rules, including
`#N/A` on shape mismatch.

`SUMX2MY2`, `SUMX2PY2` and `SUMXMY2` accept rectangular constants and give `#VALUE!` on shape
mismatch. The first two skip text/blank pairs and include logicals as 1/0. SUMXMY2 follows editor
arithmetic coercion for numeric text before squaring each difference. Explicit unions and sheet
spans require diagnosed omission in all paired functions.

### Calendar and duration formulas

Clock extraction, `DATE` and calendar extraction require a **LET-capable consumer**
(Excel 2021/Microsoft 365 or equivalent). Operands retain live dependencies and are evaluated
once; saved caches remain unchanged. Direct multi-cell/whole-axis operands require diagnosed
omission. Blank cells coerce to zero, logicals to 1/0; empty text errors and input errors survive.
Locale-dependent text parsing can differ between consumers.

| Function | Mapping and bounds |
| --- | --- |
| `TIME(hours;minutes;seconds)` | `hours/24 + minutes/1440 + seconds/86400`; fractional, negative and multi-day fields survive without native clock wrapping or field truncation |
| `HOUR(value)` | Hours 0–23 from the fractional day, including negative/multi-day serials; ISO clock precision avoids fractional-second carry into the next hour |
| `MINUTE`, `SECOND` | Minutes/seconds 0–59 after rounding to the nearest second, half ties away from zero; ISO field precision and large serials survive |
| `DATE(year;month;day)` | Truncate fields toward zero and roll months/days across years; result range 1582-10-15–9999-12-31, otherwise `#VALUE!`; years 0–99 use the default 1930–2029 window or an explicit positive null year ≤9999 |
| `TODAY()`, `NOW()` | Read the spreadsheet application's local date or date and time when it recalculates. Saved values and the workbook calculation mode survive conversion. |
| `DAYS(end;start)` | Subtract two scalar serials, preserving numeric fractions. Date text contributes its Gregorian date under DATEVALUE rules, including when mixed with a numeric operand. |
| `DATEDIF(start;end;unit)` | Floor date serials. Units `d`, `m`, `y`, `md`, `ym` and `yd` are case-insensitive. Gregorian month and year calculations cover years 1–9999 and roll excess anniversary days into the next month. Day counts accept signed 32-bit day serials. Reversed dates give `#VALUE!`. |
| `DAYS360(start;end;method)` | Truncate dates toward zero and count days on a 30-day-month calendar. Omitted or false selects the directional U.S. method, including its starting February month-end rule. True selects the European method, which caps both days at 30. Uses Gregorian years 1–9999. |
| Calc `ORG.OPENOFFICE.WEEKS`, `MONTHS`, `YEARS` | Three scalar arguments in start, end, mode order. Mode 0 returns signed elapsed whole units. Mode 1 counts Monday, month or year boundaries. Arguments truncate toward zero. Months and years use Gregorian years 1–9999. Weeks uses signed 32-bit day arithmetic within its supported bounds. |
| Calc `ORG.OPENOFFICE.DAYSINMONTH`, `DAYSINYEAR`, `WEEKSINYEAR`, `ISLEAPYEAR` | One scalar date in Gregorian years 1–9999. Returns month days, year days, ISO weeks in the date's Gregorian year, or a numeric leap-year flag of 1 or 0. Fractional serials truncate toward zero. |
| `YEARFRAC(start;end;basis)` | Elapsed year fraction for Gregorian years 1–9999. Both endpoint orders use the same positive interval. Basis `0` (also the default) uses U.S. 30/360 with February month-end rules. Bases `1`–`4` use actual/actual, actual/360, actual/365, and European 30/360. Actual/actual follows Calc and uses 366 for intervals within one leap year. |
| `NETWORKDAYS(start;end;holidays;workdays)` | Count workdays inclusively and negate reversed intervals. Floor Gregorian serials across years 1–9999. The default excludes Saturdays and Sundays. Custom weeks accept seven numeric or logical flags in a constant array, row or column, in Sunday-first order. Holidays accept a numeric scalar, constant array or explicit worksheet range. |
| `WORKDAY(start;offset;holidays;workdays)` | Move by signed workdays without counting the starting day. Truncate the start, offset and holiday serials toward zero. A zero offset returns the starting day. Uses the same holiday shapes and workweek flags as NETWORKDAYS, with Gregorian start and result dates in years 1–9999. |
| `EDATE(start;months)`, `EOMONTH(start;months)` | Truncate both arguments toward zero. EDATE keeps the day where possible and clips to month end. EOMONTH returns month end. Start and result use Gregorian years 1–9999. |
| `YEAR`, `MONTH`, `DAY` | Gregorian components of the floored serial, in DATE's result range; negative serials survive without a fictitious 1900 leap day |
| `WEEKDAY(date;type)` | Types 1–3, 11–17; omitted type 1 (Sunday = 1); empty/invalid type gives `#VALUE!` |
| `WEEKNUM(date;mode)` | Modes 1, 2, 11–17, 21, 150; omitted/empty mode 1; invalid mode gives `#VALUE!`; conventional weeks contain January 1 and can reach 54 |
| `ISOWEEKNUM(date)` | ISO weeks, also selected by WEEKNUM modes 21/150 |

The Calc calendar add-ins accept numeric serials and ISO dates or timestamps without
time zones. The date-difference add-ins accept logical mode values. Other text follows
the consumer's coercion.

`MINUTE`/`SECOND` choose ODF's shared rounded-second algorithm; its contradictory floor-minute
and unwrapped-second alternatives are not used. Calendar functions use the ODF epoch
1899-12-30. Non-default epochs require omission. DAYS and calendar extraction require the default
null year. DATEDIF, DAYS360, YEARFRAC, NETWORKDAYS, WORKDAY, month shifts and the Calc calendar add-ins require it when operands can be text. Calc can retain
time fractions in DAYS text operands, while this translation uses the OpenFormula date from text.
The early typed-calendar dependency guard still applies; general date-system translation is unsupported.
Business-day holiday ranges skip blank and text cells. Calc can count numeric text in ODS WORKDAY.
Calc's `COM.MICROSOFT.NETWORKDAYS.INTL` and `COM.MICROSOFT.WORKDAY.INTL` aliases take
a live weekend code or Monday-first mask before holidays. The latter floors fractional starts,
offsets and holidays. Alias holiday arrays also accept numeric text, ISO dates and timestamps,
and empty strings. Locale-dependent date text in a holiday array requires diagnosed omission.

Calendar extraction accepts ISO dates/date-times (space or `T` separator), preserving midnight
fractional precision and whole-hour rollover. Numeric text retains its serial. Week functions floor
numeric serials and truncate modes toward zero, including negative/large serials beyond native date
ranges; ISO years 0001–9999 retain Gregorian rules. Source importers can disagree on year ends,
mode 150 and extreme serials.
Direct generated date and day-count operands share a `LET` scope when
the formula fits native limits. Direct `IF` operands with scalar predicates can compose calendar branches
while evaluating only the selected branch. Larger expressions retain their scopes.
Pinned Calc can import empty text as blank and may fail on a retained nested `LET`.

### Criteria and lookup formulas

Criteria functions accept explicit worksheet ranges, literal numeric/logical criteria, numeric
comparisons, empty strings and whole-cell text equality/inequality. Numeric/text/logical types,
blank matching and selected errors stay distinct in single-cell array formulas. `SUMIF`/`AVERAGEIF`
size their value area from its top-left cell and criteria geometry, clipping at the native grid;
omitting that area uses the criteria range. `COUNTIFS`, `SUMIFS` and `AVERAGEIFS` combine up to
127 criteria pairs with AND and require identical row and column counts in every range.
Conditional averages omit blank, text and logical average values, including empty/numeric strings;
no selected numbers yields `#DIV/0!`. Selected errors propagate. Calc can count logical values instead.
These averages require a `LET`-capable consumer; their matching mask is evaluated once.
Calc's `COM.MICROSOFT.MINIFS` and `COM.MICROSOFT.MAXIFS` use the same multi-criteria
ranges and literal predicates. They skip blank and text values, count logical values as
1 or 0, propagate selected errors and return 0 when no numeric or logical value is selected.
Inside defined names, including validation helpers, criteria ranges must fix their worksheet and axes.

`SEARCH` accepts scalar needle, text and optional start expressions. Literal mode escapes native
wildcards in live needles. Wildcard mode uses native `*`, `?`, `~*`, `~?` and `~~` rules. With
regex enabled, literal patterns and whole `\Q…\E` quotations are supported. Active and dynamic
regular expressions require loss permission. The output requests Excel Compatibility Version 2
for Unicode character positions. Older Excel releases can count supplementary characters as two.

Text criteria and lookup keys share these case-insensitive, whole-cell policies:

| Source mode | Supported text |
| --- | --- |
| Default ODF regex | Escaped punctuation is literal; regex operators require loss permission |
| Literal | Punctuation is literal |
| Wildcard | `*`, `?`, `~*`, `~?`, `~~`; active wildcards require **Microsoft 365** or equivalent `REGEXTEST` support |

Logicals convert to `TRUE`/`FALSE`; numbers use native text conversion. Other tilde escapes,
locale-dependent coercion, dynamic criteria, ordered text and 3D criteria ranges are unsupported.

`MATCH`/`VLOOKUP`/`HLOOKUP` require explicit exact-match mode, bounded worksheet rectangles and
literal numeric/logical or text keys. `MATCH` requires
a row/column vector, including one cell. Single-cell array formulas select the first typed match;
selected blanks, empty strings, logicals and errors retain their meanings, including in composed
or repeated calls. Numeric/logical keys match numeric/logical values; literal text keys match text.

`VLOOKUP` and `HLOOKUP` accept live scalar result indexes. Fractional indexes round down. The
generated formula uses `LET` to check the live table bounds and returns an error for an invalid
index. Direct multi-cell indexes require loss permission. Numeric text conversion follows the
consumer's rules.

Unsupported: empty/digit-leading/other text keys needing numeric/logical/error/date coercion,
approximate modes, dynamic keys, whole axes, 3D areas and lookup named definitions.

Calc's `COM.MICROSOFT.XMATCH` and `COM.MICROSOFT.XLOOKUP` use native scalar formulas with
live keys and bounded row or column vectors. XLOOKUP requires equal search and return
dimensions. Both preserve exact and nearest-value match modes with literal forward,
reverse or binary search modes. Binary search requires sorted keys. Wildcard and regex
modes, named ranges as vectors, and spill results require loss permission.

Unlisted functions, inline arrays, matrix/spill formulas and labels are unsupported. Limits: 8,192 formula characters,
64 nested functions, 255 arguments per function. Invalid mapped grammar/bounds fail in either mode.

Names retain workbook/sheet scope and case-insensitive identity. The accepted profile uses letters,
digits/underscores, excludes native reference/reserved names and limits length to 255. Unprefixed
named expressions default to OpenFormula; leading `=` is optional. Duplicate scoped names fail.

Relative names rebase rows/columns from their authored base at each use. The base identifies one
existing sheet/cell. Fixed sheets and relative qualifiers naming the base sheet are supported;
omitted sheet qualifiers follow the caller. A local name keeps scope across callers. Cells,
rectangles and whole axes use guarded reference-form INDEX with caller coordinates; out-of-grid
results yield `#REF!`. Generated syntax counts toward native limits. Relative sheet displacement
and relative 3D areas are unsupported. No auxiliary data grid is added for names.

Numeric/boolean/string/empty/missing caches remain distinct. Missing caches are not invented;
rich string formula caches require diagnosed loss. Formula workbooks request automatic full
recalculation unless Calc's `AutoCalculate` configuration flag selects manual calculation. Manual
mode clears load/full/save recalculation requests and retains stored caches. The forced formula
marker still sets the cell calculate flag. For a Calc string marked `calcext:value-type="error"`,
an empty or absent `office:string-value` takes the error token from the cell paragraph. A
nonempty scalar takes precedence. Lossy conversion reports and maps Calc's `Err:502`, `Err:504`,
`Err:508`–`Err:511` and `Err:522` to `#VALUE!`, `Err:518` to `#N/A`, and
`#ADDIN?` and `#MACRO?` to `#NAME?`.
Unrecognized error tokens fail under both policies.

## Links, pictures and notes

Whole-cell hyperlinks retain URI relationships or internal cell/range/name locations, titles and
supported text fonts. Targets are never opened. Relative external links escape the ODF package:
`../manual.pdf` becomes `./manual.pdf`, preserving resolution when files share an outer base.
Streams carry no location; callers control relocation. Package-member/self-query links and XML base
overrides are unsupported. Numeric/formula cells keep their value/cache and separate display label.

Partial/differing anchors require loss permission: text survives and the first usable target can
cover the whole cell, with a warning. Other unmapped targets are omitted. Missing/malformed/nested
anchors fail. Missing simple-link type is accepted for compatibility. Repeated links use compact
ranges; the bound is 65,530 hyperlink objects per sheet, not linked-cell count.

Manifest PNG/JPEG/SVG assets stream unchanged, once per part, including unreferenced recognized members.
Container checks do not decode pixels or certify SVG rendering. SVG requires well-formed XML with
an SVG root; DTDs are prohibited. Resources are neither resolved nor fetched. The first supported
frame alternative wins. Preferred SVG uses the Office 2019+ SVG binding, with the first later
PNG/JPEG as compatibility data if supplied. SVG-only has no fabricated raster fallback;
older consumers may not display it.

Sheet frames use absolute anchors; cell frames use
one-cell or explicit two-cell anchors. Repeats receive distinct IDs/translated coordinates, retaining
absolute endpoint axes. Explicit endpoints override extents; source stacking order breaks ties.
Physical lengths map to bounded integer EMUs. Fixed dimensions are required strictly; lossy intrinsic
size/aspect fallback is diagnosed and requires raster data. An SVG-only frame without fixed
dimensions or explicit cell endpoints is diagnosed and omitted. Names/title/description and inherited mirrors survive.
Image opacity supports inherited values and opaque resets from 0–100% in increments of 0.001%.
The native multiplier preserves encoded pixel alpha, media bytes and geometry.
Inherited raster crop rectangles and `fo:clip="auto"` resets stay editable. For PNG/JPEG with
explicit physical density and no EXIF metadata, signed insets round to 0.001% of the original
image independently of frame size. The encoded image survives. Crops with no visible original
area fail. SVG, missing physical density and EXIF metadata require loss permission to omit the crop.
Fixed-size pictures with absolute anchors on left-to-right sheets retain ordered translations and
editable rotations. Cell-anchored and grouped pictures, scaling and shear require loss permission
to omit the transform.
External images, other embedded objects, other effects and picture
hyperlinks are unsupported. Missing members or malformed image containers fail.

Drawing groups with positive extents stay editable, including nested groups of supported shapes,
pictures and charts. Child order, names, titles and descriptions survive. Sheet, fixed cell and
resizing cell anchors apply to the entire group. Empty and collapsed groups, group-level
style effects and independently anchored children require loss permission.

Rectangles, circular rounded corners, circles/ellipses and straight lines map to native vector shapes.
Circles/ellipses accept center/radius or bounding-box geometry. Bounds are derived before rounding
to EMUs; zero sizes and negative positions remain explicit. Cell endpoints retain sizing priority.
Sheet, cell and cell-paragraph placements share picture anchoring, stacking and repeat rules.
Explicit solid/no-fill and solid/no-stroke policies retain RGB, fill opacity and line width;
unqualified application paint defaults require loss permission. Paragraphs, styled spans, explicit
spaces, tabs and line breaks retain text, supported script fonts and alignment/insets. Graphic
`fo:wrap-option` preserves wrap/no-wrap through defaults, parents and explicit resets. Empty
shapes retain that policy for later text insertion; hard line breaks remain independent.
Calc can drop the policy when resaving an empty shape. Overflow visibility depends on the consumer. Shape
paragraphs can exceed the cell text bound under admission. Physical corner radii use native guides
that survive resizing in Excel; Calc misinterprets these guides. Labels use the existing font
profile; automatic text color needs diagnosed fixed-color fallback. Elliptical corners, text
hyperlinks, richer text/layout and additional paint effects remain unmapped.

Partial circles/ellipses (`arc`, `cut`, `section`) retain open arcs, chords or sectors, labels and
the declared ellipse box through editable custom geometry. Both angles must be explicit; missing
angles require whole-object omission, including labels. Degrees (bare or `deg`), `grad` and `rad`
accept signed turns. Angles quantize to 1/60000 degree; distinct endpoints that collapse at that
precision, or known collapsed bounds, fail with `UnsupportedInput`. Equal endpoints retain zero sweep. Native guides preserve
ellipse parameters under unequal-axis resizing, including cell-endpoint placements. Excel's ODS
importer can ignore suffixed angles and center/radius bounds; both reference importers can drop
repeated source shapes. Label wrapping, fonts and page layout remain consumer-dependent.

Worksheet `draw:frame`/`draw:text-box` content maps to editable text boxes through the same shape
text, paint, shadow and anchoring profile. Multiple paragraphs, styled spans, explicit whitespace,
late frame metadata and empty insertion defaults survive. Frames require fixed dimensions or
cell endpoints. Linked boxes, nested lists/tables and size constraints need loss permission.
`draw:auto-grow-height`/`draw:auto-grow-width` are validated and inherited; they apply only to
text boxes. Active growth requires loss permission and retains fixed geometry plus all text;
false resets remain fixed. Calc can drop the native text-box marker and empty text defaults on
resave; font, wrapping, alignment and source-import behavior depend on the consumer.

Shape writing modes preserve horizontal LTR/RTL, Asian vertical (`tb-rl`/`tb`, `tb-lr`) and
sideways flow. Paragraph base direction is separate from shape flow and physical alignment;
`start`/`end` resolve against the paragraph direction. Styles inherit through named parents and
retain explicit resets. `page` resolves through the shape or its anchor, independently of the
worksheet view. Empty shapes retain insertion defaults without invented text. A uniform vertical
paragraph mode can supply an otherwise unspecified body orientation. Mixed paragraph orientations
and automatic direction changes after editing require loss permission; all label text remains.
Cell text, notes and print headers/footers still diagnose unmapped paragraph direction.
Excel and Calc source importers can ignore graphic modes. Calc does not fully render Mongolian
shape text and can discard horizontal column direction when importing native drawings.

Shape, picture and note shadows preserve inherited visibility, RGB, opacity and signed page offsets.
Visible shadows require a resolved color and both offsets. Hidden shadows emit no effect; inactive
parameters are not retained for later toggling. Note visibility stays independent of its shadow.
DrawingML offsets quantize to EMUs and 1/60000 degree; VML notes use Cartesian point offsets.
Resizing keeps the physical offset. Opacity accepts 0.001% increments independently of image opacity
and pixel alpha; Excel's legacy notes round opacity to a 16-bit fraction. Blur remains unmapped.
Excel can drop ODS note shadows on import, and Calc can ignore native VML shadow parameters.
Printed-note parity remains unqualified.
Source importers can also render mirrored picture shadows with different offsets despite reporting
the same parameters; the native page-vector policy stays explicit.

Polygons, polylines and SVG paths retain editable contours and view-box scaling. Paths support
absolute/relative moves, lines, horizontal/vertical segments, cubic/quadratic curves, smooth
reflections and closure, including implicit line sequences and post-close subpath restarts.
Decimal/exponent coordinates use an exact integer lattice; unrepresentable precision fails.
Polygons close; open contours retain dormant fill paint without an invented fill region.
Regular polygons and stars map explicit corner counts, concavity and signed sharpness to closed
freeform contours. Sharpness outside 0–100% is supported; two-tip stars retain the exact side of
100%. Vertices quantize to a 2^30-unit grid per axis and scale with the shape bounds. Native vertex
editing replaces source corner-count/sharpness controls. Degenerate intrinsic models require loss
permission. Pinned Calc drops source `draw:regular-polygon` elements on import.
Explicit round/bevel/miter joins and butt/round/square caps inherit through graphic styles;
miter joins use the SVG limit of four. Deprecated/unspecified join policies need loss permission.
Zero-size view boxes require diagnosed omission; malformed coordinates fail and native coordinate
bounds never clamp. Native viewport dimensions are at most 2,147,483,647; equivalent scaling can
reduce larger source dimensions. Calc can rebase contours and ignore declared dimensions, so
source/native rendering may differ even when coordinates survive. Elliptical arcs, filled paths
mixing open/closed contours, empty paths and groups remain outside this path profile.

Inline and manifest-declared charts map to editable bars and columns, areas, straight lines, XY scatter,
2-D bubbles, radar, pies and doughnuts. Bars, columns and radar charts require a category range and equally sized
value ranges.
A local automatic plot style sets horizontal or vertical bars and clustered, stacked or percentage
grouping. Percentage grouping takes precedence over ordinary stacking and uses a percent scale.
Bars use the unstyled source's light blue fill and keep the series paint for negative values.
The local value-axis style can set the category
gap from 0% through 500% and overlap from −100% through 100%, relative to one bar width.
The default gap is 100%. Three-dimensional plots and spacing outside the native range require
loss permission. Area plots support overlapping, stacked and percentage series with solid fills
and outlines. Their categories sit at tick marks. Empty cells default to zero. Overlapping areas
can use gaps. Rotated areas, gaps in stacked areas and spanning empty cells require loss permission.
Radar series preserve solid outlines, marker visibility and point overrides, and solid fill and opacity
for filled radar. Category and value directions are independent. Empty cells use the selected gap, zero
or span policy. Stacked radar and radar axis titles require loss permission.
Bubble charts keep equally sized worksheet ranges for X, Y and bubble area. Later series can reuse the
first domains. Blank coordinates and nonpositive or blank sizes produce no bubble. Solid series fill and
outline are preserved. Separate category labels, data labels, point paint and alternate empty-cell
policies require loss permission.
Clustered or stacked columns followed by ordinary lines can share one category and value axis
pair. The combination preserves worksheet ranges, paint and line markers. An explicit series
attachment can name the primary value axis. Line series after the primary series can name a
second value axis with independent scaling, ticks, title and number format. The second
category axis stays hidden and shares the primary categories and direction. Horizontal,
percentage-stacked and interleaved combinations require loss permission and omit the chart.
Cartesian axes control tick-label visibility and position independently. Visible
labels can sit beside the axis or outside either end of the perpendicular scale, including on
reversed scales. Bars and columns hide tick labels by default. The `near-axis-other-side` setting
requires loss permission and uses the usual side. Hidden labels stay hidden. An authored alternate
position for hidden labels requires loss permission.
Tick labels preserve their orientation independently of visibility. Whole turns normalize to
the same orientation. Rotations within ±90° quantize to 1/60000 degree. Larger rotations use the
default with loss permission. Stacked text keeps its direction and requires loss permission for
a simultaneous nonzero rotation.

Cartesian axes preserve major and minor grid visibility and inward, outward, crossing or absent
tick marks. Local gridline styles preserve solid RGB strokes, absolute widths, opacity and no
stroke. Dash patterns require loss permission and use solid strokes. Marks at detached labels
require loss permission and move to the axis line. Linear numeric axes preserve fixed major
intervals and derive minor spacing from the major interval and
minor divisor. A minor divisor with automatic major spacing and fixed intervals on category or
logarithmic axes require loss permission and use automatic spacing.

Lines support ordinary, stacked and percentage grouping, and can use implicit numbered categories.
Line stacks require an explicit `chart:treat-empty-cells="use-zero"` policy.
Implicit or explicit gaps and connections across blanks in line stacks require loss permission
and use zero. Rotated lines require loss permission and keep horizontal categories.
Scatter plots use numeric axes and independent X and Y ranges.
The first scatter series supplies an X range, which later series reuse when they omit their own.
Lines and scatter plots accept unequal range lengths and use straight strokes by default. Markers are
hidden by default. Plot and series styles can select named or automatic symbols. Point styles
can override or hide markers and set their color. Active markers use the series stroke color
unless overridden. Native sizes use whole points from 2 to 72. Unequal dimensions, rounding,
unmapped glyphs and image markers require loss permission.
Cartesian series preserve solid stroke colors, widths, opacity and no-stroke settings. Bars and
columns also preserve solid fills, opacity and no fill. Default strokes are hairlines. Connecting
lines and bar fills are blue, and bar outlines are black. Complex fills and dash patterns require
loss permission.
The legacy `chart:lines` flag controls connecting strokes on scatter plots and on individual
line or scatter series. A series flag overrides the scatter default and graphic stroke visibility.
Markers stay independent. A one-interval spline draws straight segments. Other plot splines
require loss permission and use native smoothing. Stepped interpolation uses straight segments
with loss permission. A line-plot visibility flag or series-local interpolation also requires
loss permission.
Ordinary lines and scatter plots can leave gaps, connect across blanks or plot blanks as zero.
Ordinary lines default to gaps. Scatter plots connect across blanks by default. Bars, pies and
doughnuts use gaps.
Charts include hidden cells by default and honor a plot style that excludes them.
Worksheet errors remain in their source cells and follow the consuming editor's chart behavior.
Ranges and series names bind to workbook worksheets, including sheets defined later.

Scatter and unstacked line, bar and column charts support editable linear, polynomial
(degrees 2–6), logarithmic, exponential, power and preceding-window moving-average
trendlines. Moving-average periods run from 2 to 255 and must be shorter than the series.
Trendlines retain solid strokes, applicable forced intercepts, and automatic equation and
R² captions where supported. Scatter regressions also preserve nonnegative forecast distances.
Other moving-average placements, custom or styled equation captions, and legacy regression
settings on plots or series require loss permission.

Scatter charts preserve X and Y error bars. Unstacked line, bar and column charts
preserve value-axis error bars. Each direction can use its own worksheet vector of the same
length as the corresponding series axis. A fixed or percentage bar uses one finite nonnegative
magnitude for its enabled directions. Solid strokes and end caps remain editable.
Standard deviation and standard error use the consuming editor's statistic with loss permission.
Asymmetric fixed values, variance, maximum-value margins and error settings on plots or
series require loss permission.

Data labels can show the linked value, category, series name and legend key. Pies and doughnuts
also show percentages. Series and point settings can override plot defaults, including
individual hidden labels and custom plain-text separators. Label positions follow the native
options for each plot. Value-only and percentage-only numeric captions preserve compatible
chart-local formats and source linkage, including point overrides. A label showing both numbers
uses default formats with loss permission when a format was authored. A plain custom caption
replaces the automatic caption. Repeated captions and series defaults become editable point
text for the current range. Calc's paired point offsets from −1 to 1 preserve relative label
placement. Absolute label coordinates, rich formatting and dynamic label fields require
loss permission.
Chart and Cartesian axis titles accept one plain paragraph or a single worksheet cell link.
A linked title retains any saved paragraph as its cache. Calc may show the cached text without
following the link. A multi-cell binding omits the title with loss permission. Title styling
and manual positioning also require loss permission.
Four legend positions, major value gridlines and drawing anchors survive.
Numeric axes preserve independent finite minimum and maximum bounds, including fractions on
percentage stacks. They support linear and base-10 logarithmic scales. Missing endpoints stay
automatic. Non-finite endpoints, nonpositive logarithmic endpoints, equal or inverted bounds,
and numeric scaling on category axes require loss permission. Cartesian axes preserve direction
and start, end or numeric crossing positions. The consuming editor may clip crossings outside
the plotted range.
Numeric Cartesian axes accept fixed number, currency and percentage formats from chart-local
automatic data styles. They can also inherit formatting from their live worksheet ranges.
An alternate fixed format on a linked axis requires loss permission and uses the link.
Linked percentage stacks display the percentage scale derived by the plot. Category-axis
formats and temporal axis formats require loss permission.
Automatic layouts ignore the corresponding cached coordinates and dimensions. A complete manual
rectangle within the authored chart viewport maps to native plot layout. A `chart:coordinate-region`
sets the inner rectangle and takes precedence over the outer `chart:plot-area` rectangle.
Partially automatic, incomplete or out-of-viewport manual layouts require loss permission and
use automatic layout.
Scatter plots support major gridlines on both axes. Pies have one value range. Doughnuts have one
value range per ring, including Calc's `chart:circle` series inside `chart:ring` charts.
An automatic plot style can set a whole-percentage hole from 10% through 90%. Without a size,
the hole uses one band's width, rounded to a whole percentage.
Defaults below 10% require loss permission. Both plots accept optional category labels.
Series and point styles preserve solid RGB fills and outlines, opacity, absolute outline width
and no fill or outline. Point styles inherit unspecified paint settings from their series. The
series RGB remains editable and automatic slices use category colors from the workbook theme.
Native point shapes carry effective paint where required, including series-wide no fill.
Repeated points keep their worksheet indices. Styled points outside the value range require
loss permission. Series and point styles preserve whole-percent slice offsets from
0% to 100%, including explicit zero overrides. Larger offsets require loss permission.
Calc renders multi-ring offsets on the outer ring. An authored clockwise direction uses
native slice order. An explicit counterclockwise direction requires loss permission and uses
clockwise slices. With no direction axis, slices use the native default. Doughnut ring direction preserves which series sits outside
while keeping the worksheet references live. Circular plot angles accept degrees, gradians or
radians. Whole-degree rotations map directly. Fractional rotations require loss permission and
round to the nearest whole degree clockwise at a tie. Other chart styles, chart-local data,
other plot types, external workbooks and replacement images require loss permission.

Embedded chart packages can include empty style sections and a generator identical to the workbook
generator. The workbook application property preserves that value. Other chart metadata requires
loss permission.

Annotations become legacy Excel notes: authors, Unicode/rich text, repeated cell attachments,
physical boxes, visibility, supported paragraph alignment and shadows survive. Empty notes do not
invent cell values. Comments/VML coexist with picture drawings. Dates/initials, text ranges, lists,
clickable text, unsupported geometry/effects and multiple notes per cell require loss permission;
lossy mode keeps supported text and only the first note. No threaded identities/replies are invented.

## Validation and filters

Validation definitions bind to filled, blank, repeated or covered cells. Whole/decimal/date/time/
text-length rules support six comparisons and inclusive between/not-between; rules can also be
prompt-only. Blank handling, plain messages, visibility, stop/warning/information actions and
dropdown flags survive. Blank acceptance/input-visible/error-visible default to true/false/false. Existing values
and caches, including invalid entries, never change.

Literal bounds retain their XML decimal spelling. Dates start at serial 61 (1900-03-01), where
date systems agree; earlier literals require loss permission. Time bounds retain day fractions,
including multi-day durations. The pre-March-1900 dependency guard also applies.

Literal lists preserve order, duplicates, empties, punctuation, Unicode and formula-like text in
veryHidden auxiliary sheets with hidden names. Only used lists create helpers; generated identities
avoid authored and unresolved helper-like references. Limits are 32,767 UTF-16 units per item and
1,048,576 items per list. More helper columns/sheets are not a processing allowance.

Live lists retain one bracketed area or supported defined name, including cross-sheet rectangles,
relative axes and whole rows/columns. Direct single-cell and one-axis sources use an inline
range when every binding stays within the grid. Excel then enforces
membership even if the source contains blanks and empty input is allowed. An omitted base is A1 on
the first source sheet. Explicit bases identify an existing cell and worksheet. Unqualified areas
follow the caller sheet. Names resolve from the base sheet with live caller coordinates. Undefined
names and sheets remain unresolved. Invalid bases fail in either mode. Relative sheet displacement
and areas spanning sheets are unsupported.

Either bound can use a bracketed single cell, supported name or supported scalar OpenFormula
expression. Date expressions, including `DATE`, `DATEVALUE` and rolling clock bounds, require
the default epoch. Single-cell bounds use the same base and caller rules. General date expressions
rebase local references to each validated cell through internal R1C1 addresses. Direct multi-cell
bounds, standalone text and array results require loss permission. Areas inside expressions must
feed supported scalar consumers. Computed date intervals use a custom rule that accepts either
bound order. Excel can store a typed January or February 1900 date identically
to a raw number, so rules distinguishing those inputs can differ after edits. Consumers also differ
when a bound evaluates to an error or a name definition changes.

`is-true-formula(expression)` supports scalar custom predicates through the same compiler and
reference/name binding. Zero is false, nonzero numbers are true, and errors reject the value;
text truth conversion follows the consumer. Blank acceptance or rejection is encoded explicitly in the
predicate, with native `allowBlank` disabled because Excel can skip named criteria when it is on.
No existing value or cache is replaced. Array and early-calendar restrictions still apply.
Other caller-sheet names use native `!` markers. Local validation aliases retain explicit name
scope. Pinned Calc cannot evaluate some caller-sheet names that Excel accepts.

Typed rules encode blank acceptance or rejection explicitly while retaining their native types;
a blank-only constraint uses a native custom rule. Pinned Calc rejects some permitted blanks under
this encoding. In Excel, named lists containing blank cells can bypass nonblank membership checks;
that consumer limitation remains unresolved.

Sorted dropdown presentation needs diagnosed unsorted fallback. Other unsupported conditions omit
the rule with warnings at bound records; rich messages/macros require diagnosed loss. Limits are
32 UTF-16 units for titles, 255 for prompts/numeric operands and 224 for errors; no truncation.
Reference/base and generated definition formulas are bounded by 8,192 UTF-16 units.
Bindings join compact rectangles, including a blank full-grid rule without cell expansion.
Missing/duplicate identities, invalid flags and late definitions fail.

Database names become ordinary defined names where representable. One header-bearing,
row-oriented rectangle per sheet maps to AutoFilter. Zero-based fields support numeric/text
relations, begins/contains/ends and negations, empty/nonempty and text selection sets. Literal
wildcards are escaped. Fields combine with AND; a field can use two same-type comparisons or
OR text selections. Source set items override condition attributes.

Cross-column OR, excess clauses, case-sensitive text, regex/ranking, advanced/copy filtering,
deduplication, extra ranges and headerless/column filtering are unsupported. Unsupported logic
omits the complete predicate; requested buttons can remain. Sorting, connections and subtotals
are diagnosed separately. Filtered field domains are qualified for text or float/percentage/currency
caches; mixed/temporal/boolean/error/merged domains require loss permission.

Stored row visibility stays separate from criteria: conversion never applies filters. Native
filterMode accompanies active criteria. Filter-hidden rows outside the mapped range, or repeated
records crossing its boundary, retain manual flags with warnings. No structured tables or
universal interactive collation/coercion/editing behavior is promised.

## Printing and views

Empty `PrinterName` and `PrinterSetup`, enabled `AllowPrintJobCancel`, and disabled
`PrinterPaperFromSetup` use the native defaults. Other values require loss permission.

Table/master/page layouts resolve named inheritance and declaring-part scope. Supported printing
includes common paper sizes/orientation, physical margins, page order/centering, grid/headings,
comment-at-end settings, first-page numbering and contiguous row/column titles. Print areas are
same-sheet absolute unions; excluded cells remain data. Missing margins use zero inches.

Row/column `fo:break-before` and `fo:break-after` retain manual `page` boundaries, inheritance,
explicit `auto` resets and each repeated occurrence. Adjacent declarations share one full-axis
break. Outer grid edges create no empty page; column-flow breaks remain diagnosed exclusions.
The limit is 1,024 manual boundaries per axis. Pinned Excel retains that count, although SDK
validation rejects counts above 1,022 rows / 1,023 columns; the published XSD permits them.
Fit-to-page scaling can suppress manual boundaries when printing. Later style edits do not rebuild them.

Scaling supports integer 10–400%, independent axis fitting and one-page total fitting. Other total
limits need 100% fallback; fractional/out-of-range percentages need diagnosed rounding/clamping.
First-page/fitting counts use native bounds (at most 32,767). Custom paper dimensions require loss
permission: standard attributes remain but Excel ignores them, and SDK/XSD validators disagree.
Side-specific layouts, automatic master sequences and independent print-only display/graphics
policies are unsupported. No pagination is calculated.

Printed headers/footers retain left/center/right regions, multiline rich text and first/even
variants. Missing variants inherit ordinary content. Explicit empties stay empty. Fixed areas
and gaps reserve margins. Page number/count, sheet name, file name/path and unformatted current
date/time stay live. Fixed, formatted, adjusted and unmapped fields, and date/time fields with
explicit values, retain their caches with a warning in lossy mode. Script-specific fonts on live
names and date/time require Latin fallback.
Fractional font sizes and automatic text color also require loss permission. Images and tables,
dynamic sizing and spacing, borders and backgrounds are unsupported. Empty background-image
resets are accepted. Encoded stories must fit 255 UTF-16 units.

Calc settings map ordered workbook/worksheet views: active/selected sheets/cells, scroll origins,
frozen axes, percentage zoom, preview mode and grid/header/zero/outline/tab flags. Frozen counts
are relative to the visible origin. Preview mode is separate from guide visibility.
Default zoom is 100% normal and 60% preview; out-of-range
10–400% needs warning/clamping. Movable splits lose their split behavior with diagnosed fallback
to active-pane scrolling. Dynamic fitting and other unmapped settings require loss permission.
Zero display and print-zero policy must agree strictly; lossy mode keeps view flags and data.
Document configuration supplies grid/header/zero/outline/tab defaults when a view omits them;
explicit views override these defaults. With no saved views, these defaults create one
native view. Configuration flags require unique typed Boolean values. Unmapped configuration
requires loss permission and names each skipped key or outer registry in its own diagnostic.

Document configuration `ShowPageBreaks` retains the stored guide policy for every worksheet,
including blank sheets, without creating views or changing manual breaks, scaling or pagination.
Excel may initialize current guide display during pagination queries; that current state is
separate from the stored policy. Calc ignores the native hide-guides flag and drops it on resave.
View-scoped declarations remain diagnosed exclusions.

`GridColor` accepts typed integers: 24-bit RGB or `-1` for automatic color. A view overrides the
configuration default, including an explicit automatic reset. Distinct final RGB colors share a
native indexed palette; at most 64 fit. Cell RGB colors and automatic foregrounds remain independent.
Other alpha-channel colors require diagnosed omission. Grid color does not control grid visibility.

`ScriptConfiguration` preserves workbook (`*doc*`) and sheet `CodeName` strings independently of
visible sheet names. Empty and unassigned identities stay absent. Names use Office's identifier
profile with at most 31 UTF-16 units. Incompatible or case-insensitively colliding names require
loss permission and are omitted without renaming. Missing sheet bindings, duplicate entries/properties
and malformed scalars fail.
These are code identities; conversion does not preserve or execute macro projects.

`LinkUpdateMode` values `0`, `2` and `3` map stored never-update, automatic-update and application-selected
workbook flags. Forced prompting (`1`) requires loss permission and falls back to the native
application-selected policy. This does not enable external formula support or make the converter
fetch/update links. Editor enforcement is unqualified: pinned Calc imports report application-selected
state for every saved mode.

See [editor save settings](properties.md#editor-save-settings) for user attribution and versions.

`EmbedFonts=false` and `IsDocumentShared=false` use the native defaults for workbook saves
and legacy sharing. Enabled values, font selection settings and embedded spreadsheet font
assets require loss permission.

`LoadReadonly` maps the workbook's read-only recommendation. `ModifyPasswordHash` preserves a
nonzero legacy 16-bit password-to-modify verifier; zero means no verifier. The two settings are
independent of sheet protection and calculation. Office requires a reservation name with a legacy
verifier, so the converter writes `Unknown` when the source supplies no such identity. No host
user information is consulted. Other verifier forms require explicit loss permission; the
recommendation survives their omission. These editing controls do not encrypt cell contents.

Calc's `VisibleAreaLeft/Top/Width/Height` settings map the workbook's own cell window when it is
embedded elsewhere. The first view selects its sheet. Resolution uses twip-rounded physical
widths and cached heights on declared rows/columns, including repeated blank spans and hidden
dimensions; undeclared geometry is not guessed. Missing or zero dimensions keep the native default.
RTL horizontal coordinates mirror about the sheet origin; the resulting logical cell window
uses the same geometry resolver. Partial-cell crops require loss permission before snapping to
whole cells. Rectangles outside the sheet's coordinate space or with unknown geometry require
diagnosed omission; rectangles beyond the worksheet bounds fail. This
preserves native window metadata, not universal embedded rendering or support for embedded content.

## Properties

Optional `meta.xml` follows the shared [document-property mappings and limits](properties.md).
Core/application/custom values and saved statistics survive independently of cell values and caches.

## Limits and evidence

Broader drawing/chart/object content and unknown
parts/extensions remain unsupported. `AllowLossy` reports omitted properties/subtrees/parts;
formula caches and supported surrounding content survive where described. It cannot make every
unsupported feature useful. Invalid merges/input, encryption, unsupported versions/scalar domains
and target bounds still fail. Inspect the diagnostics.

The authored fixtures (`tests/fixtures/features/README.md` in the source checkout) and graph/content checks
exercise mappings and exclusions. Source validity, target SDK/XSD validity, semantic fidelity,
reference package equality, editor operations and rendered pixels are separate results under the
[reference policy](conversion-baseline.md). No universal reference or visual parity is claimed.
