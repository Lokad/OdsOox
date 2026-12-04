# Spreadsheet conversion: ODS → XLSX

See the [usage example](../README.md#use-the-library) and
[stream and memory contract](memory.md) for `SpreadsheetConverter.ConvertAsync`.

## Packages and values

ODS input uses ODF 1.2–1.4, single-disk ZIP32, UTF-8 part names and stored or deflate compression.
The first entry is the stored mimetype with no local extra field and agrees with the manifest.
The reader checks package identities, paths, headers, manifest references and consumed-part CRCs.
Encryption, ZIP64, DTDs and external XML entities are unsupported. Empty script and event
registries are accepted. Script code, event bindings and unknown registry content require loss
permission and are omitted.

Schema validation is separate. Omitted column declarations are accepted for compatibility. See
`tests/fixtures/SOURCE-SCHEMA.md` in the source checkout for schema-valid and compatibility inputs.
Output uses Transitional SpreadsheetML/OPC, inline strings and deterministic order and timestamps.
ZIP32 output is limited to 65,534 parts and sizes and offsets below the ZIP64 sentinel. Worksheet
names survive. Unrepresentable names and case-insensitive duplicates fail.

| Source | Mapping |
| --- | --- |
| Blank / explicit empty string | Remain distinct |
| Strings and Unicode | Inline strings; leading `=` never creates a formula; literal OOXML escapes remain literal |
| Finite numbers | Trimmed lexical value, without a double round trip |
| Booleans | Native booleans, including false |
| Errors | ODF 1.4 explicit `error` scalars and legacy Calc error caches; seven XLSX codes |
| Dates / clock values | Native numeric values in the 1900 or qualified 1904 date system |
| Fixed nonnegative durations | Numeric days and elapsed formats, including more than 24 hours |
| Percentages / currencies | Original numeric value and supported formats; currency code retains three uppercase letters |
| Repeats / sparse blanks | Compact source records; blank ranges advance coordinates without expansion |
| Merges | Rectangular ranges and covered-cell scalar data; overlap/missing coverage fails |
| Hidden rows/columns | Preserved, including blank hidden rows and compact column ranges |

Limits are 1,048,576 rows, 16,384 columns and 32,767 UTF-16 code units per cell/note text.
The converter checks repeat arithmetic before expansion. Unknown scalar types and unmapped temporal
domains fail under both policies.

The native error type is available in ODF 1.4. Use `office:value-type="error"` with a nonempty
`office:string-value`, as specified by the schema. The prose-only `office:error` attribute,
unknown codes and display-only errors fail under both policies. Constants and caches accept
`#DIV/0!`, `#NAME?`, `#N/A`, `#NULL!`, `#NUM!`, `#REF!` and `#VALUE!`. The same tokens in ordinary
strings stay text. Unsupported captions or rich error formatting require loss permission.

Paragraph tabs, CR and LF in raw text become spaces. Spaces collapse across spans and trim at the
ends. Explicit `text:s`, tabs, breaks and NBSP survive. Without `office:string-value`, lossy mode can
retain space-only paragraphs in multiline literal strings or one trailing ASCII space in plain
single-paragraph strings, with a warning. Strict mode rejects the ambiguity. Scalar
`office:string-value` retains literal whitespace. Paragraph boundaries, hard breaks and scalar LF
enable wrapping. Lossy mode overrides conflicting no-wrap with a warning. Fixed row heights can clip.

### Calendar and number formats

January 1, 1900 maps to 1, February 28 to 59 and March 1 to 61. February 29 has no mapping.
Before March 1900, Excel can show the previous weekday and pinned Calc the previous day.
Years 1900–9999, unzoned clocks and XML end-of-day `24:00:00` use 100 ns fractional
resolution. Rounding into another day fails. Zoned or pre-1900 dates, negative durations
and calendar-month/year durations are unmapped. Fixed durations must be below 2,958,466 days.

Calendar-formatted numbers in a 1900 workbook start on March 1, 1900. Earlier typed dates
with numeric or elapsed formats fail. Cell formulas or used value-validation predicates also
prevent conversion of such early typed dates. Prompt-only controls and unused rules are exempt.

A source epoch of January 1, 1904 selects the native 1904 workbook setting when the workbook
has no charts and all typed dates start on January 2, 1904. Calendar-formatted numeric cell values
start at serial 1. Stored numbers keep their values and typed
calendar values use the 1904 serial. Calendar algorithms and dependent matching formulas require
loss permission. The 1900 fallback for other 1904 workbooks or epochs also requires loss
permission, as do displayed precision, partial-cell matching and iteration. `AutoCalculate`
selects native automatic or manual calculation.

Number styles resolve in their declaring part, with common named fallback, inheritance and
defaults. Explicit styles override typed fallbacks for ISO dates and clocks, elapsed hours
with milliseconds, two-place percentages and two-place amounts with literal currency codes.
Formatting preserves stored numbers.

Native pictures support digit padding, grouping, optional decimals, scientific notation, quoted
literals, Gregorian fields and localized names, clock and elapsed fields, AM/PM, percentage
scaling and text placeholders. One spacing `number:fill-character` of one UTF-16 code unit
can repeat to fit the column in a worksheet picture with an explicit field. Chart fills,
extra fill fields and fills with General require loss permission.

Explicit decimal pictures scale by powers of 1,000, up to a base-10 divisor exponent of
128 plus decimal slots, plus two for percentages. Other display factors require loss permission.
Engineering exponent intervals 2–30 preserve mantissa padding, including zero. Grouped mantissa
padding wider than the interval and zero sections beyond the format length require loss permission.

Explicit ungrouped decimals support `number:embedded-text` at integer positions 1–30 from the
right, or before the first digit in shorter numbers. A single-space replacement aligns optional digits.
Other explicit replacement text requires loss permission when used. With an empty replacement and only optional
digits, Excel shows the decimal point on whole values, so this combination also requires loss permission.

Omitted decimal precision uses native General and can display differently from the source
editor. Fixed-precision en-US and en-GB worksheet decimals and percentages, plus en-US USD,
support parenthesized negatives with optional red. The `value()>=0` map selects a matching plain
picture for nonnegative values. Separate positive, negative and zero sections follow live edits
in these decimal and percentage pictures with matching locale tags, volatile sign branches and
an explicit zero picture. The zero picture supports literal text and an optional fixed-precision
decimal field. It can keep a fixed-decimal percentage field when both sign sections use
percentages. US decimal sign branches accept a literal dollar prefix.

Named de-DE, es-ES, fr-FR, it-IT and nl-NL fixed-precision decimal and percentage pairs
keep a matching nonnegative section and red parenthesized negatives with loss permission.
Grouped pictures with one required whole digit can add optional fractional digits after at
least one required fractional digit. Decimal pairs can keep a matching literal unit suffix
formed by a space and ASCII letters, with an optional degree sign before the letters.
Excel uses its configured decimal and grouping separators.

Qualified en-US and en-GB decimal and percentage sections keep black, blue, cyan, green,
magenta, red, white and yellow. The cell font stays independently editable. The native palette and
percentage zero pictures require loss permission in differential formats. A fourth section
accepts one text placeholder and literal affixes. Excel can apply an affix to text returned by
formulas or typed numeric-looking strings. Calc can display these edits without it.

`number:rfc-language-tag` overrides split two-letter language and country codes with an
optional four-letter script. A lone `en` or `US` selects en-US. Fixed Microsoft locale IDs
include scripts and numeric regions such as az-Cyrl-AZ and en-029. Unscripted Azerbaijani
uses Latin. Explicit chart tags require a fixed ID.
[Microsoft locale IDs](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-lcid/a9eac961-e77d-41a6-90a5-ce1a8b0cdb9c).

Worksheet locales fr-DZ, sw-TZ, gsw-CH, en-KE and ca-AD have standard fallbacks fr-FR,
sw-KE, de-CH, en-GB and ca-ES, respectively. Calc can use its profile locale for sw-KE
and drop named tags on save. Excel can save a locale placeholder instead of the standard fallback.

- Explicit ja-JP `gengou` supports short and long era names, padded numeric era years
  and mixed Gregorian years.
- Explicit zh-TW `ROC` supports Minguo years, era names and mixed Gregorian years.
  Dates before 1912 with a Minguo year or era field require loss permission because editors differ.
- Thai date styles support Gregorian and Buddhist fields with Western or Thai digits.
  Mixed Gregorian and Buddhist years require diagnosed Gregorian fallback. Explicit short
  Thai transliteration also keeps digits in worksheet decimals, percentages, mixed
  `# ??/??` fractions and amounts with an explicit Thai baht prefix. Editing a baht
  format to use Western digits can lose its separate Thai locale tag on Calc resave.
- In fa-IR date styles, all calendar fields must select `persian` to retain that calendar.
  Mixed calendars require loss permission. Explicit short Persian transliteration keeps Persian
  digits in dates and numbers. Pinned Calc shows Gregorian dates and Western digits in scientific notation.
- Arabic and Hebrew dates use the Gregorian calendar. Saudi Arabic Hijri weekdays with Western
  digits retain their calendar in weekday-only pictures and the same names beside Gregorian
  date fields. Arabic Gregorian dates and numbers support short Arabic-Indic transliteration.
- Explicit short Devanagari (hi-IN, mr-IN, ne-NP) and Bengali (bn-IN, bn-BD) transliteration
  preserves worksheet digits in two-decimal numbers, two-decimal percentages and HH:MM:SS clocks.
  Ungrouped two-decimal currency styles also retain explicit ₹ in hi-IN, mr-IN and bn-IN
  and ৳ in bn-BD. The symbol must match the style locale and appear as a prefix
  with optional space or a suffix after one space.
- Myanmar (`my-MM`) date, currency and number styles support explicit short Burmese
  transliteration and use Western digits when omitted. On XLSX import Calc can change the
  digits or currency or fraction display.

Other calendar or numeral systems require diagnosed fallback. Date names follow recognized tags.
On XLSX import Calc uses its profile locale for tags including az-Cyrl-AZ, bs-Cyrl-BA,
es-419, es-CU, es-US, fr-029, fr-CD, fr-CM, fr-HT, fr-MA, fr-RE, hr-BA, ru-MD and both
Serbian scripts in BA. Month and weekday names, grouping, separators and AM/PM can vary by editor and region.

Other conditional or colored number styles, unmapped locales, automatic ordering and implicit
currency symbols require diagnosed fallback. Limits are 30 digit or decimal positions,
seven fractional second digits, 255 characters per code and 200 distinct custom codes per
workbook, Excel's lower cross-language limit.
[Excel number formats](https://support.microsoft.com/en-us/excel/get-started/available-number-formats-in-excel)

Fraction pictures support fixed denominators 1–32,768 and explicit all-nine maxima
of 1–30 digits. Numerator and denominator alignment, integer padding and grouping are
independent. Omitting `min-integer-digits` selects an improper fraction. Zero keeps an
optional whole part. Fraction fallbacks require loss permission.

Sign pairs match by picture and locale unless specified.

| Locale or profile | Editable pictures and limits |
| --- | --- |
| en-US, en-GB, fr-FR | `# ??/??`, `??/??`, `# ???/???`, `???/???`, `# ?/8`, `# ?/16`, `# ??/32`. Matching ` ft` in en-GB and fr-FR for `# ??/??`. |
| de-DE, it-IT, es-ES, nl-NL | Ungrouped mixed `# ??/??` and `# ?/16`, plus `# ???/???` in es-ES. |
| en-US, en-GB | Grouped `#,##0 ??/??` and `#,##0 ???/???` with optional matching ` ft`. Fixed grouped `#,##0 ?/8` and `#,##0 ???/100`. |
| en-US worksheet | `# ??/??` capped at 99 supports blue negative parentheses. Matching named pictures support `value()>=1` with red parentheses below 1. This threshold requires loss permission in differential formats. |
| en-US, nl-NL worksheets | Cap 99 for nonnegative values and 999 for red negatives. Loss permission in differential formats. |
| Fully zero-filled numerators | Two or three digits in mixed and improper en-US, en-GB and fr-FR pictures, or grouped en-US and en-GB pictures. Matching ` ft` in two-digit grouped English or ungrouped mixed British and French pictures. |
| Worksheet pairs with loss permission | Red parentheses in it-IT improper `??/??` and de-DE grouped `#,##0 ??/??` capped at 99. Named en-US pairs use fixed sixteenths for nonnegative values and red thirty-seconds for negatives. |
| Named de-DE grouped variable worksheet pairs with loss permission | Cap 99 or 999, with optional or zero-filled numerators and red negatives. Both sections can keep matching ` ft` or ` m`. |
| Named en-GB grouped variable worksheet pairs with loss permission | Cap 99 or 999 with red negatives keeps matching ` m`. The three-digit zero-filled picture keeps matching ` ft` or ` m`. |
| Named fr-FR grouped variable worksheet pairs with loss permission | Cap 99 or 999 with red negatives keeps matching ` ft` or ` m`, including `#,##0 00/??` and `#,##0 000/???`. |
| Named es-ES, it-IT and nl-NL grouped variable worksheet pairs with loss permission | Cap 99 or 999, optional numerators and red negatives, with or without matching ` m`. Excel grouping and small-nonzero captions can differ. |
| Named de-DE, en-GB, es-ES, fr-FR, it-IT and nl-NL grouped fixed worksheet pairs with loss permission | `#,##0 ?/16`, `#,##0 ??/32` and `#,##0 ??/64` keep red negatives and optional matching ` ft` or ` m`. The same profile covers `#,##0 ?/8` in de-DE, es-ES, fr-FR, it-IT and nl-NL. Excel uses its configured grouping separator and can round midpoint captions differently. |

Ungrouped en-US worksheets keep two blank whole slots in standalone pictures and matching
sign pairs. Fixed sixteenths use two optional numerator slots. With loss permission,
`?? ??/??` and `?? ???/???` keep matching red negative sections and diagnose near-zero
rounding differences.
Differential formats require loss permission for blank-whole pairs. A Calc
maximum numerator width equal to its explicit minimum is redundant in a fixed
worksheet fraction.

Extended zero-filled numerators need explicit minima and worksheet caps of 99 or
999. Wider numerator maxima keep leading optional slots up to 30 total slots.
With loss permission, en-US worksheets retain `# ??/00` capped at 99. Other
extended zero-filled denominators, grouped sign pictures and suffixes require loss permission.

- Explicit maxima through eight digits widen to the same-width all-nine bound as needed.
  One warning covers widening, clipping excess denominator padding, or both.
- With no maximum, explicit numerator minima 0–30 and denominator minima 0–8 select
  a finite picture. A zero denominator minimum keeps one optional slot. The warning
  gives the chosen maximum (9–99,999,999).
- Other unspecified or unsupported maxima and excess padding use General with a warning.
  Wider fixed-denominator padding is omitted with a warning.

Fraction rounding leaves stored numbers, formula caches and units intact.
Excel uses its configured grouping separator and normalizes typed negative zero.
Spacing and near-zero captions can differ. Capped it-IT improper and de-DE or fr-FR
grouped optional pictures can show zero for small nonzero values. Excel can show
one fewer zero in rounded-zero mixed pictures with zero-filled numerators. In
`# ??/00`, Excel hides the rounded-zero fraction and Calc displays `0/01`.
Fixed-fraction midpoints can also differ in either branch of the en-US fixed pair. At one denominator digit,
Excel suppresses mixed `±0.0625` and shows improper `0/1`. Calc shows `±1/9`.
Excel also suppresses `±1/99999999` and can show different nonzero approximations in wider
pictures. Excel retains all-nine widths 8–30 with zero or full denominator padding.
Columns need display room. Pinned Calc uses General at widths 9–18 in ODS and XLSX.
At 19–30 it shows a one-digit fraction in ODS and General in XLSX. Other readers can
ignore large maxima or source style scope.

Date, time, percentage and currency cells also retain exact source type, value and unit.
The `extLst/ext` with URI `urn:lokad:odsoox:source-scalar:1` contains `scalar` in
`urn:lokad:odsoox:source-data:1` with original ODF `office:*` attributes. Temporal values
use canonical calendar or ISO-duration spelling. Native display and calculation use
floating-point precision.

## Styles and geometry

Font declarations and script-specific families retain roman, swiss, modern, script and decorative
hints in inherited cell styles and rich runs. Direct hints need a face on the same element. Matching
names merge complementary alias and direct hints within their scope. Conflicting hints or names
keep the alias declaration with loss permission. Changing face clears its former classification.
System-family selection and active pitch require loss permission. Explicit names survive. Empty
content-local declarations skip the pitch warning when there are no alias references or embedded
drawings with uncertain scope.
Unused font faces can omit the family. A reference to an unbound face requires loss permission
and keeps the direct or inherited font. A named Calc reset may use the workbook default instead.
Font-family lists require loss permission and keep the first named family. Later choices can affect
rendering when the first family or an individual glyph is unavailable. A quoted comma within one
family stays in the written name with loss permission because Calc can normalize it on XLSX save.
Conditional family changes and header/footer family hints require loss permission.

Named and automatic styles keep declaring-part scope. Parents resolve within their family. Cycles
and missing references fail. Properties resolve in order from cell style and parents through row,
column and family defaults. Omission continues lookup. Explicit normal/none resets it. Flattening
keeps named cell gallery entries and materializes blank intersections only where combined formatting
differs from native defaults.

| Property group | Supported subset / bounds |
| --- | --- |
| Fonts and rich spans | Latin, East Asian and complex profiles; family/alias, absolute 1–409 pt size, bold/italic; shared underline, strike and RGB/automatic color; family names ≤31 UTF-16 units |
| Cell formatting | Solid RGB/transparent fill, outer/diagonal borders, left/center/right/justify, top/middle/bottom, wrap, shrink and rotations 0–90 or 270–359° |
| Borders | Solid/dotted/dashed/double, native thin/medium/thick width profiles, with a zero width removing the line |
| Style tables | Named styles ≤255 UTF-16 units; at most 65,490 distinct cell formats |
| Physical lengths | pt, pc, in, cm, mm. Row height ≤409 pt and column width ≤255 units for the default cell font |

Border shorthands require width, style and RGB. Solid horizontal and vertical borders from
0.255 mm inclusive to 0.275 mm exclusive map to native thin. Other profiles use
0.01 pt tolerance around 0.75, 1.5 and 2.25 pt. Quantizing outside these bounds needs loss
permission. The two diagonals, `style:diagonal-bl-tr` and `style:diagonal-tl-br`, inherit
and reset independently. Conflicting diagonal colors or patterns keep only the top-left
to bottom-right line with loss permission. Independent double-line widths require loss permission.
Padding, language and other properties are unsupported.

Explicit `style:text-align-source="fix"` uses inherited paragraph alignment, defaulting to left.
`value-type` aligns strings left and other fixed scalars, including booleans and errors, right.
The selector and paragraph alignment inherit independently. Omission uses paragraph or native
general alignment. Formula type-dependent alignment falls back to general with loss permission.
Conditional selector changes require loss permission. Dormant type-dependent alignment is lost
for future edits. Rich numeric/Boolean display text needs loss permission and keeps its typed
cache. Nested spans inherit and reset against the effective cell font. Underline type and style
inherit separately. Width `auto` and color `font-color` use native size and text color. Separate
cell underline colors or thicknesses need loss permission.

Script profiles inherit independently and unspecified fields use Latin. Literal cells, notes and
print text select fonts by the ODF script table. Weak characters follow the preceding script,
initially Latin. Tabs and line breaks use Latin. Alias lookup keeps part scope. Compiled text
keeps selected fonts for existing runs. Dormant script profiles are lost for edits. Font-source
declarations and embedded fonts are omitted with loss permission. Font names survive. Conversion
leaves installed fonts and external sources unopened.

Formula results and number/text pictures requiring multiple script fonts need loss permission.
Formula results fall back to Latin because the recalculated type and value are unknown. A fixed
literal picture can use one font. Relative sizes and explicit script overrides require loss
permission.

`style:use-window-font-color` selects automatic text color independently of `fo:color`.
Opacity of 100% and Calc's zero-opacity marker paired with an explicit automatic selector map to
opaque text. Other opacity values require loss permission. RGB still inherits while automatic
color is active. Explicit `false` restores that RGB or black. This applies to cell fonts, rich
spans, notes and conditional colors. Flattened styles lose dormant RGB for edits. Automatic color
depends on the system. Adaptive dark-background printing and general Excel behavior are unqualified.

Row height and optimal sizing use saved heights without measuring text. An explicit
default sizing flag without a cache uses 15 pt. Repeated fixed heights keep their own row records.
Wide runs of styled blank cells keep a style on each explicit cell. Changes to column and row defaults
leave those cell styles intact. Fixed column widths convert to 1/256-character
units using 96-DPI maximum digit widths for regular Arial 10/12, Aptos 11, Calibri 11, Times New
Roman 11 and Verdana 10. Other default fonts use an Arial 10 approximation with a warning. Visible styled
columns with implicit widths use the 96-DPI native default estimate. Named column styles keep
declared widths. Excel's inherited columns follow the sheet default, including after unhiding.
Calc can use its application default when unhiding from XLSX. Display varies with DPI and font
substitution. Automatic and relative column sizing are unsupported. The fallback is Arial 10, General.

Table `style:writing-mode` keeps horizontal layout (`lr-tb`/`lr`, `rl-tb`/`rl`) across defaults,
parents and resets. `page` selects the page layout direction. Omission keeps the table default
regardless of page direction. All saved views receive the resolved direction. Cell addresses,
formulas, values, merges and text reading order remain independent. Vertical or sideways layout
needs loss permission.

### Protection

Sheet protection controls editing in the unencrypted XLSX output. Protected sheets allow selection
of locked and unlocked cells by default. Cell styles retain edit locks and formula visibility across
inheritance, resets, row and column defaults, and blank cells. Both flags apply under sheet protection.
Formula results stay visible. Supported conditional styles keep both flags and their resets. The
fixed style applies when no condition matches.

Calc's `loext:table-protection` retains separate locked/unlocked selection options and permissions
for row and column insertion and deletion, filters and pivot tables. Values are `true`/`false`
with XML whitespace allowed. A present element denies omitted options. An absent element permits
selection. Historical `table`/`officeooo`
element and selection aliases are accepted. Options stay dormant on unprotected sheets. Pivot
permissions apply independently of pivot table support.

Two-byte base64 keys with `table:protection-key-digest-algorithm` set to
`http://docs.oasis-open.org/office/ns/table/legacy-hash-excel` copy to the XLSX legacy verifier
without password recovery. Zero and verifiers on unprotected sheets also survive. Other
algorithms, including default SHA-1, second digests and incompatible keys require a warning and
loss permission to drop the password requirement.

Cell `table:protected="false"` keeps style protection. `true` requires loss permission to omit
the independent lock. Malformed flags fail. Whole-cell hiding needs loss permission and keeps
the cell locked and the formula hidden. Displayed content stays visible. A hidden number format
would keep it hidden after unprotection.

### Conditional styles

Ordered table-cell maps keep six numeric relational comparisons and between/not-between with
literal XML decimals, retaining operand spelling and order. Targets are common named cell styles
with inherited properties and declaring-part number formats. Differential formats keep font
effect resets, RGB or automatic text color, RGB fill, supported borders, non-temporal pictures
and cell protection. Omitted values inherit the combined cell, row and column base.

Incompatible script effects fall back to Latin with loss permission. Font face and size, alignment,
thick or double outer borders and temporal picture changes also need loss permission. The complete
predicate and supported effects survive. Cell maps mask row then column maps even without a match.
Sparse and blank bindings use compact rectangles without adding values. Conditional diagonal
directions and paint resolve together against the saved base. Later base edits leave those
diagonals fixed. Pinned Calc renders the qualified rules. Excel PDF export can show fixed diagonals
despite correct `DisplayFormat` results.

Unsupported predicates omit the full ordered mapping with warnings. Fixed style and data survive.
Unsupported cases include string or formula predicates, nested targets, other style families,
data bars, color scales and icon sets. Editor style assignment leaves saved ODF map bindings fixed.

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

See the profiles for [finance](#finance), [text conversion](#text-conversion),
[numerals and radices](#numerals-and-radices), [type and reference tests](#type-and-reference-tests),
[arithmetic and arrays](#arithmetic-and-rounding), [aggregates](#product-sums-and-subtotals),
[statistics](#statistical-formulas), [dates and durations](#calendar-and-duration-formulas),
and [criteria and lookups](#criteria-and-lookup-formulas).

- Basic aggregation includes `SUM`, `AVERAGE`, `MIN`, `MAX`, `COUNT`, `COUNTA`, `COUNTBLANK`, `PRODUCT`, `SUMSQ`.
- Basic arithmetic and angle functions include `ABS`, `INT`, `TRUNC`, `ROUND`, `ROUNDUP`, `ROUNDDOWN`, `SIGN`,
  `SIN`, `COS`, `TAN`, `ASIN`, `ACOS`, `ATAN`, `ATAN2`, `PI`, `SINH`, `COSH`, `TANH`,
  `ASINH`, `ACOSH`, `ATANH`, `ACOTH`.
- Logic and type functions include `AND`, `OR`, `XOR`, `NOT`, `TRUE`, `FALSE`, `ISERROR`, `ISERR`, `ISNA`,
  `ISNUMBER`, `ISTEXT`, `ISLOGICAL`, `ISBLANK`, `ISNONTEXT`, `NA`.
- Text and reference functions include `LEN`, `LEFT`, `RIGHT`, `MID`, `LOWER`, `UPPER`, `TRIM`, `EXACT`,
  `REPLACE`, `REPT`, `SUBSTITUTE`, `ROW`, `COLUMN`, `ROWS`, `COLUMNS`.
- The `ORG.OPENOFFICE.` prefix applies to `DAYSINMONTH`, `DAYSINYEAR`, `ISLEAPYEAR`,
  `MONTHS`, `WEEKS`, `WEEKSINYEAR` and `YEARS`.

Scalar comparisons accept cells, literals, arithmetic, concatenation and `INDEX` over
one worksheet reference with the default calendar. `IF`, `CHOOSE`, `IFERROR` and `IFNA`
can select these operands and blanks. Booleans compare as 0/1. Numeric comparisons use
Calc's near-equality tolerance and distinguish representable integers. Text equality is
case sensitive by default. An explicit false flag uses case-insensitive equality. An
explicit true flag requires loss permission for ordered text or equality outside this
profile. Locale affects ordering. When both operands select error cells, the right
cell's error takes precedence. Other errors follow evaluation order.

Single-cell arrays can share comparisons across logical expressions and homogeneous
`IF` branches. Mixed-type `IF` conditions can share one repeated pair. Long logical
formulas can share `INDEX` positions across lazy branches and supported error handlers.

`IF` with only a condition returns a logical. An omitted third argument gives `FALSE`.
An explicitly empty branch gives numeric zero. A mixed-type `IF` can keep its native outer
conditional and result type in Calc when the condition compares a cell with a numeric
literal of magnitude at least `1E-280` and one arm uses a generated scope. Scalar logical
and rounding functions can share scopes for conditional text operands. Composed `AND` and
`OR` keep eager errors and native range handling.

`COM.MICROSOFT.IFS` and `COM.MICROSOFT.SWITCH` keep ordered scalar branches and editor
coercion. Unmapped omissions and explicit unreduced ranges require loss permission.

`IFS` allows 127 pairs. Omitted conditions are false. With literal or supported error
results, text coercion covers one direct-cell condition or one or two followed by a
`TRUE()` fallback. Empty or unrecognized text yields `#VALUE!`. With two supported
cell-to-number equalities and a `TRUE()` fallback, `IFS` shares comparison bindings for numeric,
Boolean and text literals and supported errors. It checks the second equality only
after a false first result.

`SWITCH` allows 126 pairs and a default. With a direct-cell selector and numeric literal
keys, a standalone scalar worksheet `SWITCH` matches the keys' spelling in the editor's
calculation locale. Physical blanks fall through, logicals match zero or one, and numbers and
errors keep their behavior. The mapping matches Calc in en-US and cs-CZ and Excel
with a decimal point. A composed scalar expression applies the same mapping to one
retained `SWITCH`, preferring a direct call, then a direct result arm of an unchanged
three-argument scalar `IF`, then a complete scalar `POWER` operand. Rewritten or
ambiguous sites and keys exceeding XLSX bounds use native coercion.

Native `CHOOSE` preserves Boolean and text results. `IFNA` needs two scalar arguments
and uses its fallback only for `#N/A`.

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
| `RATE` | Same cash flow and timing rules. The guess selects the root. An omitted guess starts at 10% with retries. Empty arguments and blank cells start at zero. Nonpositive periods give `#VALUE!`. Undefined rates or non-convergence give `#NUM!`. General `LET` composition needs loss permission. |

A whole-cell Calc `FV` can take `IRR` as its entire rate argument. `IRR` needs a
local vertical range and a live local guess. The remaining `FV` operands can be
local cells, numeric literals or permitted omissions.
It can also take a `RATE` with six explicit operands, including the guess.
`RATE` and the remaining `FV` operands accept local cells or numeric literals.
Optional `FV` operands may be omitted.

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

A complete worksheet `LET` supports one or two local bindings to `N(cell)`,
numeric literals or arithmetic over earlier bindings. At least one `N` must
read a direct cell. The body accepts numbers, locals and arithmetic over them.
Other bindings, nested `LET` and array contexts require loss permission.

#### Text conversion

Excel uses Microsoft 365 regex functions for these parsers.

| Function | Live inputs and limits |
| --- | --- |
| `VALUE` | Qualified en-US numbers, currency, percentages, dates and clocks with the default worksheet epoch. Dates use the two-digit year window. Arrays also use `MAP`. Excel returns `#NUM!` for nonzero subnormals. Editable text in names or validation, unions and multi-sheet references require loss permission. |
| `NUMBERVALUE` | Editable text and separators, with Calc rules for omitted separators, grouping before the decimal point, XML whitespace and trailing percentages. Excel also uses text functions and can round subnormals to zero, return `#VALUE!` or round large values to 15 significant digits. |
| `DATEVALUE`, `TIMEVALUE` | Scalar dates, clocks and date-times. `DATEVALUE` requires the default epoch and applies the two-digit year window to short numeric and month-name dates. `TIMEVALUE` requires default date settings. Local spellings can vary by editor. |

`FIXED` optionally groups digits. `DOLLAR` adds locale-specific currency with a
leading minus in en-US. Both format editable scalars, use editor separators,
floor precision, accept −15 through 15 and default to two places. An explicit
empty `DOLLAR` precision gives zero places. Excel can give `#NUM!` on scaling
overflow and `#VALUE!` for extreme finite currency amounts.

`TEXT` formats an editable worksheet scalar using a literal picture of up to
128 characters. `IF`, `IFERROR`, `IFNA` and `CHOOSE` can select among supported
pictures. Arbitrary format text and other codes require loss permission.

- Number pictures cover decimals, grouping, scaling, percentages, scientific
  notation, quoted affixes, sign and zero sections, and two-section negative
  thresholds.
- Calendar pictures use the default epoch and the Julian-to-Gregorian cutover.
  They cover `yyyy-mm-dd`, `yyyy/mm/dd`, `dd.mm.yyyy`, both slash orders with
  two- or four-digit years, `yy`, `yyyy`, `mmm`, `mmmm`, `ddd`, `dddd` and
  `NNNN`. Excel uses Microsoft 365 regex functions to parse date text. Calendar
  names and separators follow the editor locale.
- Clock pictures allow hours, minutes, seconds, AM/PM and up to nine fractional
  second digits. Standalone brackets such as `[hh]:mm:ss` display signed elapsed
  time, with `#FMT` text above 4,294,967,295 seconds. A full date can prefix a
  clock with a space or a quoted or escaped `T`. Brackets stay visible in a
  combined date-time picture. A date prefix or an operand that may be nonnumeric
  requires the default epoch and a qualified two-digit year window.
- Mixed fractions such as `# ?/?` use one to three `?` positions on each side.
  Fixed denominators such as `# ?/16` accept integers 1–9999 without leading
  zeros. Both preserve Calc's padding, rounding and `#FMT` text at magnitudes
  of 2³² or above. Editable fraction inputs require the same date-system
  settings for date-text coercion. Excel uses Microsoft 365 array functions
  for variable denominators.

`COM.MICROSOFT.TEXTJOIN` and `COM.MICROSOFT.CONCAT` accept scalars and
rectangles. Unions and 3-D ranges require loss permission. `TEXTJOIN` allows a
rectangular delimiter, a scalar skip-empty flag and 252 text arguments.
Whole-cell Calc `TEXTJOIN` with a literal text delimiter and `TRUE()` or `FALSE()` skip-empty
flag accepts literals, direct local cells and ordered local ranges. The single-cell array
formula keeps ranges independently editable and preserves blanks, error order and Boolean
`1` or `0`. Other rectangular fields use native Boolean coercion. Multiple-field translations
over 8,192 characters require loss permission and keep the native formula.
The same editable fields work in both arms of a whole-cell `IF` that tests a direct
local cell with `ISBLANK`, `ISERROR` or `ISNA`. Each arm accepts a text literal or eligible
`TEXTJOIN`. Whole-cell `IFERROR` and `IFNA` accept an eligible `TEXTJOIN` and either
a text literal or a second eligible `TEXTJOIN`. The 8,192-character limit covers the
combined formula. A direct local-cell fallback requires loss permission because its
result type can change after deletion and reopening.
`CONCAT` reads in row order, treats omissions as empty text and supports
more than 253 arguments. The editor controls text coercion and result
length. Generated `LET` formulas keep operand order for `CONCAT`, `TEXTJOIN`
and `CONCATENATE`. Live conditional character offsets, concatenation and
reductions such as `SUM(LEN(...), LEN(...))` can share a scope. `EXACT` returns
a live logical in both editors.

`ORG.LIBREOFFICE.REGEX` supports live worksheet text and match positions.
Excel requires Microsoft 365 regex functions. Patterns cover case-sensitive
literals, ranges, nested unions, intersections and differences, common Unicode
properties, groups, alternation, quantifiers and anchors. Replacements can use
numbered and named captures. `IF`, `IFERROR`, `IFNA` and `CHOOSE` can select
authored patterns and replacements.

Later matches generally require a consuming pattern or the empty pattern.
For a standalone call on a live cell, bare `^`, `\A` and `\z` also allow
global or second replacement with plain literal text, or second extraction.
A second replacement keeps the text and a second extraction gives `#N/A`.
Calc can omit LF/CRLF when XLSX formulas read rich-text cells. Formula-produced
line breaks remain visible. Unsupported syntax, excess Excel regex nesting
and unbounded pattern or replacement text require loss permission.

| Scalar function | Character rules |
| --- | --- |
| `CLEAN` | Removes control and unassigned Unicode characters using `LET` and Unicode regex. Blanks give empty text, logicals give `1` or `0`, and errors propagate. Unicode assignments and decimal separators follow the editor. |
| `CHAR` | Truncates numbers in [0, 256) to bytes and maps bytes above 127 to U+FFFD. |
| `CODE` | Reads the first encoded byte of the leading UTF-16 code unit. Empty text and surrogates give zero. |
| `UNICHAR` | Converts numbers to text, including NUL, noncharacters and isolated UTF-16 surrogates. Excel uses `REGEXREPLACE` for NUL and noncharacters. |
| `UNICODE` | Reads the first code point, including isolated surrogates. Logicals use `1` and `0`. A hidden worksheet preserves Calc's leading-digit rounding for normal finite numbers. Subnormals use the editor's decoder. |

`CHAR` and `CODE` follow Calc's UTF-8 rules and use Microsoft 365 regex
functions in Excel. Explicit areas and unions require loss permission.
With default calendar settings, `CLEAN` and `UNICHAR` accept live worksheet
`INDEX` selectors. Zero positions intersect the caller. Areas without a
scalar selector require loss permission.

#### Numerals and radices

`ROMAN`, `ARABIC`, `DECIMAL` and `BASE` intersect scalar worksheet references
and operate elementwise in qualified reductions. All four and the signed
radix conversions use `LET`. `ARABIC` and `DECIMAL` also use modern array
functions. Explicit reference operators and multi-sheet ranges require loss
permission, as do defined expressions and validation formulas for
`ARABIC`, `DECIMAL`, `BASE` and signed radix conversions.

| Function | Rules |
| --- | --- |
| `ROMAN` | Formats 0–3999 in modes 0–4. Zero gives empty text. Omitted and blank modes use zero. Calc's approximate flooring and coercion apply, including logical modes 0/1. With the default epoch, ISO date text uses Calc serials, including January and February 1900. |
| `ARABIC` | Reads case-insensitive Calc ASCII numerals for 0–3999. Blank and empty text give zero. Invalid numerals, numbers and logicals give `#VALUE!`. |
| `DECIMAL` | Reads ASCII digits in bases 2–36, with leading spaces or tabs, hexadecimal `x` or `0x` prefixes and `h` suffixes, and binary `b` suffixes. Case is ignored. Blank and empty text give zero. Invalid digits give `#VALUE!`. Large values use editor binary64 precision. |
| `BASE` | Zero-pads nonnegative numbers in bases 2–36 with Calc coercion and approximate flooring. Excel preserves unsigned integers below `2^64`. Wider values use `SCAN`, with `MAP` for wide array elements. Literal widths over 32,767 that produce text require loss permission. Edited widths above that limit give `#VALUE!`. |
| Signed radix conversions | Read up to ten ASCII binary, octal or hexadecimal digits with two's-complement signs. Truncated widths must be 1–10. Empty text omits the width. A blank width cell gives zero and then `#VALUE!`. Calc rounding applies, including flooring negative fractions for `DEC2HEX`. Worksheets intersect first-operand ranges. Constant arrays can use a scalar width elementwise. Excel uses `REGEXTEST` for numeric and date text. |

Signed radix conversions include `BIN2DEC`, `BIN2HEX`, `BIN2OCT`, `DEC2BIN`,
`DEC2HEX`, `DEC2OCT`, `HEX2BIN`, `HEX2DEC`, `HEX2OCT`, `OCT2BIN`, `OCT2DEC`
and `OCT2HEX`.

#### Type and reference tests

With a `LibreOffice/` generator tag, standalone `ISNUMBER` on one live cell
counts logicals as numbers. Blanks, text and errors give false. The saved
result stays Boolean. A complete scalar `IF` can use the same test with
literals, direct cells, cell negation or the tested cell times a numeric literal.
Standalone Calc `COUNT` counts logicals in direct local cells and ordered
local ranges. Separate arguments and the members of one explicit local
reference union (`~`) each count independently, including repeats and overlaps.
Deleting a complete member of that union makes the whole count zero.
A whole-cell scalar expression can negate `COUNT` over one direct reference
or union, or combine it with one numeric literal in a single addition,
subtraction, multiplication or division. A whole cell can also combine two direct
local `COUNT` unions in one of those operations, with optional parentheses. A complete Boolean comparison can compare
two direct local `COUNT` unions, with optional parentheses, or a direct `COUNT` form with a
nonnegative integer literal up to 2^53 in either order. The two-union comparison can drive
a whole-cell `IF` whose branches are both text literals or both Boolean literals.
Whole-cell `NOT` and `N` accept the two-union comparison as their complete operand.
`NOT` negates the Boolean result. `N` returns `1` for true and `0` for false.
Whole-cell `AND` and `OR` accept exactly two such comparisons and return a Boolean.
Either can drive a whole-cell `IF` with two text, two Boolean or two numeric literals.
That `IF` can also pair text with `NA()` or `1/0`, or choose between those
two errors. Only the selected branch supplies a result.
One arm can also use `N(cell)` on a direct local cell and pair it with a
numeric literal. Deleting the cell returns `#REF!` only when that arm is selected.
A whole-cell scalar `IF` can use the comparison over one direct reference or union.
Its branches accept scalar literals, direct cells and literal error expressions and
evaluate only when selected. Separate references qualify for text-literal and
`TRUE()`/`FALSE()` branches. With numeric or live-cell
branches, Calc can show a selected number as logical after deleting a COUNT
argument and reopening. COUNT skips
blanks, text and cell errors. A translated formula beyond the
XLSX length limit uses native `COUNT` with loss permission. When an editor
deletes a complete separate argument, Excel drops its contribution immediately.
Calc shows `#REF!` until the workbook is reopened. With loss permission,
whole-cell `IFERROR(COUNT(...), literal)` preserves logicals in separate direct local
references and accepts a text or signed numeric fallback. Excel can return the surviving
count immediately after deletion while Calc still selects the fallback.

`XOR` tests for an odd count of nonzero numbers or true logicals. Ranges,
names and separate union members skip text and blanks. Direct text, text in
arrays or no usable values give `#VALUE!`. Omissions count as false, and
ordinary argument arithmetic uses scalar intersection.

`ERROR.TYPE` classifies seven standard errors and otherwise gives `#N/A`.
Complete scalar `SQRT`, `LN`, `LOG10` and `LOG` keep Calc's `#N/A` domain
classification, directly or through one `IFNA` with a literal or qualified
error fallback. In two-argument `LOG`, a first-operand error literal precedes
a computed base error. Direct multi-cell areas, unions and
`ORG.OPENOFFICE.ERRORTYPE` require loss permission.

The classifier also covers directly selected math over literals, qualified
errors or direct cells in the following complete operands.

- `IF`, `CHOOSE`, `IFERROR` and `IFNA` keep branches lazy. `CHOOSE` selectors
  and `IFNA` primaries for classified fallbacks need a direct cell or qualified
  constant. `IFERROR` catches primary domain errors.
- `SWITCH` uses literal numeric match keys with a direct-cell or qualified
  constant selector, including typed keys for live cells. The optional
  default uses ordinary result mapping.
- `IFS` allows direct math arms with one live direct-cell condition and an
  optional `TRUE()` fallback. Other results must be qualified constants.
  See [Formulas and names](#formulas-and-names) for predicate coercion and
  literal result types.

`TYPE` gives 1 for numbers, 2 for text, 4 for logicals, 16 for errors and 64
for arrays. Formula references use the evaluated type. Computed predicates
stay logical, including supported scalar `IF` branches. Scalar
computed-pattern `XLOOKUP` keeps Calc's code 8 for successful formula
references. Calc XLSX import can classify stored logicals as 8. Scalar areas
intersect the caller and give `#VALUE!` on a miss. In `SUMPRODUCT`, Calc can
repeat an array type code where Excel uses one scalar code. Direct unions
and multi-sheet ranges require loss permission.

`N` keeps numbers, maps logicals to 1/0 and gives zero for text and blanks.
`T` keeps text and gives empty text for numbers, logicals and blanks. Both
propagate errors. Explicit multi-cell areas and reference operators require
loss permission.

`ISFORMULA` tests direct single-cell references, qualifying names and
reference expressions, including formulas that return an error. Values and
invalid selections give false. Explicit multi-cell operands and reference
operators require loss permission. Nested scalar `IF`, `IFERROR`, `IFNA` and
`CHOOSE` preserve cell selection, including omitted `IF` branches and live
`INDEX` over named ranges. `ISREF` tests reference identity, including ranges,
unions and cells with errors. With default calendar settings, both accept
live worksheet `INDEX` positions in scalar formulas. `ISFORMULA` intersects
the caller for zero positions.

Saved `[#REF!]` references and `#REF!` literals keep their errors in value
expressions and handlers. Geometry queries on a saved error give the native
invalid-argument result (`Err:504` in Calc and `#VALUE!` in Excel).
`OFFSET` checks position or size errors before the invalid reference.

`SHEET` looks up the authored index by current sheet, a reference's first
sheet or a case-insensitive name. `SHEETS` counts authored sheets in its
reference or workbook. Calc's multi-argument form adds spans with repeats
and overlaps. Three-dimensional endpoints follow sheet moves. Indexes,
counts and lookups skip generated tabs even after moves. Generated ordinal
tabs avoid referenced names. Invalid types and missing names give `#VALUE!`.
Operand errors propagate.

Absent sheets give `#REF!` for cells and `#NAME?` for ranges. `IFERROR` catches
calculated errors and passes through a selected absent cell reference. In a
union, a selected absent sheet operand gives a catchable error.

Scalar `SUM` accepts a union with one `IF` choosing between two single cells,
both live or one absent. Conditions include compiled scalar comparisons,
`TRUE()`, `FALSE()` and `NA()`. Two live choices also allow `ISBLANK`, `ISTEXT`,
`ISERROR` or `ISNA` on one live cell. Parentheses and additional numeric
literals are supported. The union counts logicals numerically and keeps
reference order and repeats. A bare cell condition with an absent choice
requires loss permission because editor text coercion varies.

| Complete reference argument | Result |
| --- | --- |
| `:` | Follows the outermost live endpoints, including across sheets and over every endpoint in a list. |
| `!` | Intersects bracketed single-sheet references, qualified selectors and cross-sheet ranges built from live selectors. Lists retain each nonempty pair. An empty intersection gives `#NULL!`. Intersections needing native 3-D grid bounds require loss permission. |
| `~` | Keeps every area across sheets, including duplicates and overlaps. |

Sheet queries give the index or count for one surviving area and `#VALUE!`
for multiple areas. `AREAS` counts surviving areas regardless of cell contents,
with one area for a 3-D range. Its scalar inputs give `#VALUE!` and defined-name
operands require loss permission.

`CELL`, `AREAS`, `SHEET`, `SHEETS`, fixed `OFFSET` geometry and qualified
`INDEX` positions retain resolved union errors. Scalar `IFERROR` and `IFNA`
can select references for these queries, including through scalar `IF` or
`CHOOSE`. Array error tests and unknown primary extents require loss permission.

On absent or failed anchors, `OFFSET` accepts scalar `IF` positions and sizes
that select bounded integers or explicit errors. `ERROR.TYPE` classifies a
complete call directly or through `IFNA` with a literal or qualified explicit
error fallback. Live fallback cells, arithmetic within the classifier
argument, raw cell positions and live range geometry with an absent endpoint
require loss permission.

`CELL` accepts literal `COL`, `ROW`, `SHEET`, `ADDRESS`, `CONTENTS` and `TYPE`.
It reads the top-left cell of a single-sheet range, fixed range name or
qualified `INDEX`, `OFFSET`, `IF`, `CHOOSE`, `IFERROR` or `IFNA` reference.
Scalar error selectors use caller intersection. Failed references propagate
errors, and out-of-grid `OFFSET` uses native editor errors.

- `ADDRESS` returns absolute A1 text with rename-aware cross-sheet qualifiers.
  Excel uses Microsoft 365 text and regex functions.
- `CONTENTS` maps blanks and logicals to numbers and preserves text, numbers
  and errors.
- `TYPE` gives `b` for blanks, `l` for text including empty strings, and `v`
  for numbers, logicals, error cells, self references or omission.

Omitted position and `ADDRESS` operands use the formula cell. Explicitly
empty references give `#REF!`. Omitted `CONTENTS` is circular and requires
loss permission, as do unsupported properties.

#### Arithmetic and rounding

Use an editor with `LET` for live recalculation. Direct transpose dimension
queries and fixed scalar matrix calculations in defined expressions and
validation bounds can use simpler formulas. Explicit unreduced ranges in
scalar-only groups require loss permission.

| Functions | Rules |
| --- | --- |
| `BITAND`, `BITOR`, `BITXOR`, `BITLSHIFT`, `BITRSHIFT` | Floor scalar operands. Masks and shift inputs must round to unsigned 48-bit integers. Negative counts reverse shifts. Wide right shifts clear the value. Left shifts scale by powers of two within editor limits. |
| `COT`, `CSC`, `SEC` | Reduce scalar radians for precision near poles. Magnitudes above 2⁶⁴ give `#VALUE!`. `COT` and `CSC` give `#NUM!` at zero. |
| `DELTA`, `GESTEP` | Test numeric equality or a threshold. Omitted or empty-text second operands use zero. |
| `EVEN`, `ODD`, `ISEVEN`, `ISODD` | One scalar, with error propagation. `EVEN` and `ODD` use Calc’s near-integer approximation, round away from zero, coerce numeric and logical text and treat blanks as zero. Predicates accept numbers and logicals and report errors for text and blank references. With default calendar settings, live `INDEX` selectors accept cells or calculations over one worksheet range. Zero selects a row, column or area for caller intersection. |
| `QUOTIENT`, `MROUND` | Two scalars. `QUOTIENT` approximates near integers before truncation. `MROUND` follows Calc for opposite signs and decimal midpoints. Both treat blanks as zero and give `#VALUE!` for formula-produced empty text or overflow. With valid operands, a zero divisor gives `#VALUE!` and a zero multiple gives zero. Calc’s XLSX importer can reorder errors when both operands fail and `IF` or `CHOOSE` selects a cell reference. |
| `MOD` | Calc’s approximate floor and subtraction give the remainder the divisor’s sign. Zero divisor gives `#DIV/0!`. Non-finite or out-of-range results give `#VALUE!`. Blanks and explicit empty arguments use zero. Supports worksheet intersection and elementwise `SUMPRODUCT` within editor numeric limits. |
| `MUNIT` | Identity matrix from one scalar dimension with Calc numeric coercion and near-integer flooring. Unqualified array shapes require loss permission. |

Determinants, inverses and products accept numeric and logical matrix cells.
Text and blanks give `#VALUE!`. Computed matrices use worksheet arrays.
Defined expressions and validation bounds require fixed scalar operands.

| Functions | Matrix rules |
| --- | --- |
| `MDETERM` | Square matrices. A computed matrix cannot share a scalar formula with an implicitly intersected range or name. Extreme or near-singular determinants can differ by editor. |
| `MINVERSE` | Follows `MDETERM` constraints. Returns an inverse to array consumers or fixed result ranges. Native singular-inverse errors become `#VALUE!` when the determinant is zero. |
| `MMULT` | Evaluates worksheet arrays. Expression errors take priority. Mismatched dimensions give `#VALUE!`. Matrix-cell errors propagate by result position. |

Transposition, filtering (including fallbacks), slicing, row and column
selection, expansion, stacking, flattening and wrapping require loss permission
to return possible physical blanks as empty text. A literal flattening mode
that drops blanks avoids this fallback. Both sorts require loss permission
for possible text or error keys, physical blanks in results and some singleton
type queries.

Expansion, flattening and wrapping require cached results for grid-ending
control ranges in array context, or for a constructed control array mixed
with an implicitly intersected control range outside array context.

| Functions | Selection and array rules |
| --- | --- |
| `TRANSPOSE` | Swaps worksheet rows and columns. Strict mode accepts known value-producing operands and direct dimension queries. Arrays can conflict with neighboring implicit intersections. |
| `COM.MICROSOFT.FILTER` | A live mask selects rows or columns on positive numbers or true. Mask text and errors give errors. The fallback can be a value or array. Complete scalar `COUNT(FILTER(...))` and `SUM(FILTER(...))` also accept potential blanks from a fixed local data column and a distinct, row-aligned fixed local mask with a numeric literal fallback. |
| `COM.MICROSOFT.SEQUENCE` | Live row-major progression with scalar dimensions, start and step. Omitted or empty slots default to 1 in valid calls. Dimensions use Calc’s approximate floor and must fit the XLSX grid. Preserves fixed result rectangles. |
| `COM.MICROSOFT.SORT` | Sorts rows or columns by live field indexes and orders, including matrix controls. The first occurrence sets a field’s order. Strict mode accepts qualified numeric and logical fields with companion text. Matrix direction flags require loss permission. |
| `COM.MICROSOFT.SORTBY` | Sorts by live row or column keys with stable ties, scalar orders and fixed result rectangles. Strict mode accepts numeric and logical constant keys and supported type predicates. Matrix orders require loss permission. |
| `COM.MICROSOFT.UNIQUE` | Live scalar flags select the first occurrence of each row or column, or only unique occurrences. Strict mode accepts qualified numeric, logical and simple text keys. Physical blanks, locale-sensitive keys and matrix flags require loss permission. |
| `COM.MICROSOFT.TAKE`, `COM.MICROSOFT.DROP` | Slice a rectangular value array with live scalar counts. Positive counts start at the beginning, negative counts at the end and omission keeps the axis. Preserve fixed result rectangles. With loss permission, Calc’s whole-cell 4×3 array over a fixed local 4×3 reference plus zero, a fixed local two-row count range, and literal column count 1 retains both original count cells as live inputs. Inserting a cell between them can change the Calc result because the target excludes the inserted count. Other multi-cell counts require caches. |
| `COM.MICROSOFT.CHOOSEROWS`, `COM.MICROSOFT.CHOOSECOLS` | Select, reorder or repeat rows or columns with live signed scalar or rectangular indexes. Read selector matrices down each column in turn. |
| `COM.MICROSOFT.EXPAND` | Pads a rectangle with a live value and output dimensions. Dimension arrays are read per output position. Omitted axes keep their size. |
| `COM.MICROSOFT.HSTACK`, `COM.MICROSOFT.VSTACK` | Append live values and rectangular arrays. Gaps between unequal inputs return `#N/A`. Referenced errors stay in place. |
| `COM.MICROSOFT.TOCOL`, `COM.MICROSOFT.TOROW` | Flatten a rectangle in row or column order with live flags, including arrays read per output. Ignore modes can drop physical blanks, errors or both. Formula-produced empty text stays. Empty selections return `#N/A`. The unfiltered vector must fit the XLSX axis. |
| `COM.MICROSOFT.WRAPCOLS`, `COM.MICROSOFT.WRAPROWS` | Wrap a vector into columns or rows with live count and padding, including arrays read per output. The count sets padding even beyond vector length. Omitted padding gives `#N/A` and explicit empty padding gives zero. Output must fit the XLSX grid. |
| `COM.MICROSOFT.TEXTBEFORE`, `COM.MICROSOFT.TEXTAFTER` | Extract text by live delimiter match. In delimiter rectangles, the first delimiter in column order wins ties. Negative instances count backward through forward matches. Case mode, end matching and fallback stay live. Other arguments are scalar. Intermediate match arrays must fit the XLSX grid. |
| `COM.MICROSOFT.TEXTSPLIT` | Splits rows, then columns. Live delimiter rectangles read text entries and break ties in column order. Empty-field and case modes stay live. Uneven rows use text padding or `#N/A` if omitted. Text, modes and padding are scalar. Intermediate arrays and the formula must fit XLSX limits. |

| Functions | Numeric rules |
| --- | --- |
| `GCD`, `LCM` | Live scalars, ranges, reference unions, names and integer constant arrays. Ranges skip text and blanks. Scalar numeric and logical coercion uses zero for omissions. Negative inputs give `#VALUE!`. LCM divides before multiplying and rounds live intermediates to editor precision. Range or name reductions and calls with more than two operands use `REDUCE` and `LAMBDA`. |
| `SQRT`, `LN`, `LOG10`, `LOG`, `ASIN`, `ACOS`, `EXP` | Calc coercion and worksheet intersection, including elementwise `SUMPRODUCT`. Blank and empty literal cells use zero. Formula-produced empty text, negative square roots, nonpositive logarithm inputs and invalid bases give `#VALUE!`. One-argument `LOG` uses base ten. An empty argument in two-argument `LOG` uses zero. |
| `FACT`, `FACTDOUBLE` | One scalar with Calc’s near-integer rounding. Values rounded above 170 and 300, respectively, give `#VALUE!`. `FACT` rejects negatives. |
| `COMBIN`, `COMBINA`, `PERMUT` | Use Calc’s near-integer floor and reject oversized selections, including in `COMBINA`. `COMBINA(0;0)` gives zero. Recalculation uses `SEQUENCE`. See matrix `PERMUT` below. |
| `PERMUTATIONA` | Uses Calc’s near-integer floor for both operands. Negative inputs give `#VALUE!` and zero selections give one. In `SUMPRODUCT`, paired statistics and supported matrices, singleton axes broadcast and missing positions in unequal operands give `#VALUE!`. Unequal arrays use `SEQUENCE`. |
| `MULTINOMIAL` | Scalars, rectangular ranges and constant arrays. The first operand uses Calc’s signed 32-bit coercion. Later operands round separately. Excel also uses `LAMBDA`, `REDUCE`, `HSTACK` and `SEQUENCE`. Unions and 3-D ranges require loss permission. |

Directed rounding uses `LET` and Calc’s near-integer approximation on scalars.
Sign checks use operand signs even when their product would underflow in Calc.

| Forms | Sign and mode |
| --- | --- |
| `CEILING`, `FLOOR` | OpenFormula sign constraint. Significance defaults to one. Explicit zero yields zero for valid operands. Mode changes rounding direction for negative values. |
| `CEILING.MATH`, `FLOOR.MATH` and their `COM.MICROSOFT.` aliases | Ignore the significance sign and accept mode. |
| `CEILING.PRECISE`, `FLOOR.PRECISE`, `ISO.CEILING` and their `COM.MICROSOFT.` aliases | Absolute significance and mathematical direction. |
| `COM.MICROSOFT.CEILING`, `COM.MICROSOFT.FLOOR` | Legacy two-argument rules permit positive significance for a negative value. Legacy `FLOOR` with zero significance and nonzero value yields `#VALUE!`. |

`ACOT`, `DEGREES`, `RADIANS` and the hyperbolic functions take one scalar
with editor precision, coercion and domain errors. `ACOT` returns principal
radians. `COTH`, `SECH` and `CSCH` use `LET` with reciprocal `TANH`, `COSH`
and `SINH`. `COTH` and `CSCH` give numeric errors at zero.

`POWER` and `^` preserve grouping and Calc’s scalar coercion, with `LET`
as needed. A single retained scalar power parses text in Calc’s calculation
locale and keeps Excel’s coercion. Retained powers in eager text concatenation
can share one `LET` with that coercion, including one inner scalar power used
directly as the base of a power with a positive literal exponent. A complete
scalar `CHOOSE` with a local cell selector and two to thirty powers with
positive normal literal bases selects the base and directly referenced local
exponent before coercion. Thirty is Calc’s limit for `CHOOSE` value arms.
The shared formula must fit XLSX limits.

Zero to the power zero gives one. Negative bases accept integer exponents
and approximate reciprocals of odd integers. Calc’s range behavior can vary
with platform and grouping. Excel gives `#NUM!` when powers of nonzero bases
and exponents underflow its normal range. Matrices follow Calc coercion and
errors. Singleton axes broadcast and other axes crop with `TAKE` to the
shorter extent. Negative bases require integer exponents with two matrix
operands. One matrix also supports odd roots. Precision near numeric limits
and for subnormals depends on the editor.

Matrix `PERMUT` in `SUMPRODUCT` and paired statistics uses `PERMUTATIONA`’s
shape rules, multiplies in Calc order and gives `#NUM!` on overflow. Direct
operands and products of live calls can share factors and preserve grouping,
operand errors and overlaps on unequal non-singleton axes. Products of three
or more calls accept `INDEX` over a rectangle with in-range integer literals
selecting a cell, row, column or full range. Recalculation uses `VSTACK`,
`HSTACK` and `TAKE`.

#### Product sums and subtotals

`SUMPRODUCT` evaluates each computed argument once and sums corresponding
products. Mismatched rows or columns yield `#VALUE!`. Logicals use 1/0, blanks
and text use zero, and errors propagate even beside a zero factor. With a live
depreciation slice in an operand, text skips the entire position, including cell errors there.
Within each argument, arithmetic and comparisons retain array evaluation and
scalar broadcasting. Rectangular constant arrays are supported. Up to 255
arguments fit within the formula limit. Wide calls keep literals and references
direct and split computed operands across `LET` scopes as needed. Pinned Calc
can reject nested native `LET` scopes in compound formulas. With a numeric
literal as the other argument, the outer `SUMPRODUCT` keeps a wide nested
call live through literal addition or the true arm of a scalar `IF` with a
numeric literal or qualified error as its alternate result.

`SUBTOTAL` takes literal codes 1–11 or 101–111 and explicit same-sheet references
per argument. Both groups exclude mapped filter-hidden rows and nested subtotals.
Codes 101–111 also exclude manually hidden rows. With codes 1–11, manually hidden
rows within an AutoFilter or filter-hidden rows outside the mapped range require
loss permission. XLSX's single row-hidden flag can lose the distinction on import.
Lossy conversion omits the affected formula and keeps its saved value.

`COM.MICROSOFT.AGGREGATE` supports literal COUNT (2), COUNTA (3), and SUM (9)
with literal integer options 0–7 and one ordered cell rectangle on the formula
worksheet. Use explicit range notation, including `A2:A2` for a single cell.
Excel projects one position per cell in column order and counts logicals as 1/0
in numeric reductions. Single-cell INDEX ranges retain native row visibility
and nested-aggregate exclusions. Calc retains explicit range identity through
save and reopen, including after a range shrinks to one cell. An upstream
`SUBTOTAL` can already differ in Excel when a later manual hide overlaps a live
filter.

Option-6 reductions map complete scalar worksheet formulas to single-cell XLSX
arrays. One explicit ordered rectangle on the formula sheet must fit in one
XLSX column (1,048,576 positions). The sample includes logicals as 1/0 and
hidden and nested numbers, and skips data errors. Excel can zero subnormal
inputs and outputs. Range growth past the limit gives `#VALUE!` in Excel
for all but the variance and deviation functions below.

| Function code | Result and arguments |
| --- | --- |
| AVERAGE (1) | Sums down columns with compensation and Calc's final cancellation rule. An empty sample gives `#DIV/0!`. |
| MAX (4), MIN (5) | An empty sample gives zero. |
| STDEV (7), STDEVP (8), VAR (10), VARP (11) | Use a compensated mean and Calc's approximate subtraction before squaring residuals. Excel retains normal results when squares are subnormal. Sample functions need two values and population functions need one, with `#DIV/0!` for insufficient data. If the range grows past the vector limit, Calc still reduces it and Excel gives `#NUM!` when enough values qualify. Full range deletion gives `#REF!` through reopening. |
| MEDIAN (12) | Halves the sum of the two center values for even samples. Empty samples give `#VALUE!`. |
| MODE (13) | Smallest tied mode, or `#VALUE!` without repeats. Full range deletion gives `#REF!` through reopening. |
| LARGE (14), SMALL (15) | A direct rank cell on the formula sheet propagates errors. Empty or invalid ranks give `#VALUE!`. Calc's integer approximation rounds positive ranks up for LARGE and down for SMALL. |
| QUARTILE.INC (17) | Accepts a literal integer 0–4, a direct selector cell on the formula sheet, or that cell plus zero. Live selectors use Calc's approximate floor. An empty sample gives `#VALUE!`. |
| QUARTILE.EXC (19) | Accepts live literals, direct cells, `cell+0` and `IF(ISBLANK(cell), number, cell)`. Calc's approximate floor applies before checking 1–3. Selector errors precede a deleted sample range. |
| PERCENTILE.INC (16), PERCENTILE.EXC (18) | Accept live scalar selectors, including literals, direct cells, arithmetic and `IF(ISBLANK(cell), number, cell)`. Selector errors precede range reads. INC includes 0 and 1. EXC requires an interior percentile whose rank lies inside the sample, such as `0.5` for one value. |

Quartile 2 uses the median rule in both quartile functions. Quartiles 1 and 3
and both percentile functions interpolate between neighbors within their rank
ranges.

For a QUARTILE.INC sample saved as `[#REF!]`, invalid numeric quartiles report an
invalid argument. Other selector values and errors report the broken reference.
After live deletion, a failing selector can stay visible in XLSX while Calc's ODS
reopen reports the deleted reference. PERCENTILE.INC, PERCENTILE.EXC and
QUARTILE.EXC accept a saved `[#REF!]` sample with a direct local cell, numeric
literal or `NA()` selector. QUARTILE.EXC also accepts a local cell plus zero.
Invalid numeric selectors report an invalid argument. The exclusive functions
propagate selector errors.

Other function codes, bare data cells, computed ranges, multiple areas, defined
expressions, validation rules and authored arrays require loss permission.

### Statistical formulas

`FREQUENCY` uses `LET` and dynamic arrays for live worksheet or array inputs.
Results keep fixed rectangles, inclusive column bins in authored order and an
overflow count. The first duplicate bin gets the boundary count. Empty bins
return one count. Referenced blanks and text are skipped, logicals count as 1/0
and bin errors take precedence over data errors.

Both arguments accept bracketed reference lists in source order, including
repeats and cross-sheet areas. Lists exceeding one XLSX column, standalone
horizontal bins, 3-D areas, computed list members, defined expressions and
validation rules require loss permission.

Excel numeric aggregates usually skip referenced blanks, text and logicals,
coerce direct logicals and numeric text, and propagate errors. A-function samples
skip blanks and count referenced or literal text as zero and logicals as 1/0.
Direct areas and unions in scalar selectors require loss permission.

Chi-square, Student’s t and F distributions and quantiles floor degrees of freedom
using Calc’s approximation. Chi-square and F quantiles accept [0, 1) on the left
and (0, 1] on the right, with zero at the included endpoint and precision in extreme tails.
Beta functions need positive shapes and increasing bounds, defaulting to [0, 1].
`NORMDIST`, `POISSON`, `EXPONDIST`, `BETADIST`, `GAMMADIST` and `CHISQDIST`
default to cumulative. An empty flag selects density or mass in the first four.

| Formulas | Domains and results |
| --- | --- |
| `NORMDIST`, `NORMINV`, `STANDARDIZE`, `LEGACY.NORMSDIST`, `LEGACY.NORMSINV`, `COM.MICROSOFT.NORM.DIST`, `COM.MICROSOFT.NORM.INV`, `COM.MICROSOFT.NORM.S.DIST`, `COM.MICROSOFT.NORM.S.INV` | Normal density, cumulative probability, quantiles and standard scores. |
| `LOGNORMDIST`, `LOGINV`, `COM.MICROSOFT.LOGNORM.DIST`, `COM.MICROSOFT.LOGNORM.INV` | Omitted mean is zero, omitted deviation is one and empty deviation is zero. Nonpositive inputs give zero cumulative probability and `#NUM!` for density. Inverse probabilities outside (0, 1) give `#NUM!`. |
| `POISSON`, `COM.MICROSOFT.POISSON.DIST` | Nonnegative count and positive mean. |
| `BINOMDIST`, `COM.MICROSOFT.BINOM.DIST` | Four arguments select mass or lower cumulative probability. Successes run from zero to the trial count and probability from zero to one. Zero trials and endpoint probabilities give exact results. |
| `BINOM.DIST.RANGE` | Mass for one count or an inclusive interval for two. An empty upper bound supplies zero. Excel computes the interval natively. Pinned Calc may fail to import it. |
| `CRITBINOM`, `COM.MICROSOFT.BINOM.INV` | First success count whose cumulative probability reaches the threshold. Zero trials or either probability at zero return zero. Other endpoints return the trial count. |
| `NEGBINOMDIST`, `COM.MICROSOFT.NEGBINOM.DIST` | Legacy mass accepts signed counts with a sum greater than one. The four-argument form needs nonnegative failures and positive successes. Both accept probability endpoints. Excel can retain small probabilities that Calc rounds to zero. |
| `HYPGEOMDIST`, `COM.MICROSOFT.HYPGEOM.DIST` | A fifth argument selects cumulative probability and is optional for `HYPGEOMDIST`. Valid but impossible outcomes have zero mass. For large populations the fallback covers sample or success groups, or their complements, up to 512. |
| `WEIBULL`, `COM.MICROSOFT.WEIBULL.DIST` | Density and cumulative probability for nonnegative inputs and positive shape and scale. At zero, density is `1/scale` for shape one, zero above one and `#NUM!` below one. Scaling retains small probabilities and wide finite densities. |
| `EXPONDIST`, `COM.MICROSOFT.EXPON.DIST` | Positive rate and zero for negative inputs. Retains small probabilities and finite tail densities. |
| `GAMMA`, `GAMMALN`, `COM.MICROSOFT.GAMMALN.PRECISE` | Gamma accepts positive values and negative nonintegers and preserves precision near integer poles. Log gamma needs positive values and retains small results around one and two. |
| `ERF`, `ERFC`, `COM.MICROSOFT.ERF.PRECISE`, `COM.MICROSOFT.ERFC.PRECISE` | Error and complementary error functions. A second `ERF` argument sets a signed interval’s upper endpoint. Omission or an empty slot uses one argument. Narrow intervals and same-sign tails retain precision. |
| `FISHER`, `FISHERINV` | Correlation transform inputs strictly between −1 and 1, or any finite input for the inverse. Both act pointwise in authored arrays. |
| `GAMMADIST`, `COM.MICROSOFT.GAMMA.DIST` | Density and cumulative probability with positive shape and scale. Negative inputs give zero for `GAMMADIST`, `#NUM!` for its Microsoft alias. At zero, density gives `#DIV/0!` for shape below one. Retains finite tails and precision around large means. |
| `GAMMAINV`, `COM.MICROSOFT.GAMMA.INV` | Quantiles on [0, 1), with positive shape and scale. Small quantiles retain precision. Shapes from 8,192 use a normal approximation. |
| `CHISQDIST`, `COM.MICROSOFT.CHISQ.DIST` | Left-tail probability or density, zero at the origin. Negative inputs give zero in OpenFormula and `#NUM!` for the Microsoft spelling, which limits degrees of freedom to 10¹⁰. |
| `LEGACY.CHIDIST`, `COM.MICROSOFT.CHISQ.DIST.RT` | Right-tail probability. OpenFormula gives one for nonpositive inputs. The Microsoft spelling gives `#NUM!` for negative inputs. Large degrees of freedom use a scaled gamma-tail approximation. |
| `CHISQINV`, `LEGACY.CHIINV`, `COM.MICROSOFT.CHISQ.INV`, `COM.MICROSOFT.CHISQ.INV.RT` | Chi-square quantiles. From 16,384 degrees of freedom, uses a normal-quantile expansion. |
| `LEGACY.TDIST`, `COM.MICROSOFT.T.DIST`, `COM.MICROSOFT.T.DIST.RT`, `COM.MICROSOFT.T.DIST.2T` | Student’s t density and tails. Modern left and right forms accept signed inputs. Legacy and two-tailed forms require nonnegative inputs. Small densities and tail probabilities retain precision. |
| `TINV`, `COM.MICROSOFT.T.INV`, `COM.MICROSOFT.T.INV.2T` | Student’s t quantiles for probabilities between zero and one, exclusive. Two-tailed inverses also return zero at one. Extreme quantiles retain precision. |
| `FDIST`, `LEGACY.FDIST`, `COM.MICROSOFT.F.DIST`, `COM.MICROSOFT.F.DIST.RT` | F density and tails with each rounded degree in [1, 10¹⁰). Omitted or empty density/cumulative selector uses cumulative. Negative inputs give zero for `FDIST` and `#NUM!` otherwise. Pointwise tails use worksheet reshape and matrix functions within consumer array limits. |
| `FINV`, `LEGACY.FINV`, `COM.MICROSOFT.F.INV`, `COM.MICROSOFT.F.INV.RT` | F quantiles with the same degree bounds. |
| `BETADIST`, `COM.MICROSOFT.BETA.DIST` | Density and cumulative probability. Outside the interval, `BETADIST` returns zero density and saturates cumulative probability. The Microsoft spelling gives `#NUM!`. |
| `BETAINV`, `COM.MICROSOFT.BETA.INV` | Quantiles on [0, 1]. Zero and one return the respective bounds. Concentrated shapes use the authored interval. |
| `PHI`, `GAUSS` | Standard normal density and centered cumulative probability. Very large finite inputs yield zero density and signed one-half probability. Excel rounds subnormal results to zero. |
| `CONFIDENCE`, `COM.MICROSOFT.CONFIDENCE.NORM`, `COM.MICROSOFT.CONFIDENCE.T` | Normal and Student’s t margins. Alpha in (0, 1), positive deviation and sample size at least one after Calc’s approximate floor. Student’s t at size one gives `#DIV/0!`. Retains small probabilities and wide finite margins. |

Poisson, binomial mass and quantile, negative binomial and hypergeometric counts
use Calc’s approximate floor. Excel can differ at large counts or give `#NUM!`.
Hypergeometric arrays use `MAP`, which can give `#NAME?` in pinned Calc.

Percentile, quartile, rank, percent rank, geometric, harmonic and trimmed means,
and A-functions accept ranges, rectangular constants and unions of separate
sample areas. `MODE`, `PERCENTRANK`, `GEOMEAN` and `HARMEAN` require loss
permission for 3-D samples and embedded unions.

| Formulas | Sample and selector rules |
| --- | --- |
| `MEDIAN` | Nonempty argument. Empty numeric samples give `#NUM!`. |
| `MODE` | `MODE.MULT` gives the smallest tied mode or `#N/A` without repeats. Counts logicals as 1/0 and omitted arguments as zero. Skips text and blanks in ranges, names, arrays and unions of separate references. Direct text gives `#VALUE!`. Live samples use `LET` and may use `SEQUENCE`. |
| `SMALL`, `LARGE` | Two nonempty arguments. Scalar ranks can use reductions such as `SUM(area)`. `SMALL` floors rank and `LARGE` rounds away from zero. Invalid ranks or empty numeric samples give `#NUM!`. |
| `PERCENTILE`, `QUARTILE`, `COM.MICROSOFT.PERCENTILE.INC`, `COM.MICROSOFT.PERCENTILE.EXC`, `COM.MICROSOFT.QUARTILE.INC`, `COM.MICROSOFT.QUARTILE.EXC` | Scalar selectors, with quartile indices rounded down before validation. |
| `RANK`, `COM.MICROSOFT.RANK.EQ`, `COM.MICROSOFT.RANK.AVG` | Scalar value and order. Descending for omitted or zero order, ascending otherwise. `RANK.AVG` averages ties. Other forms use the first tied rank. Direct sample text stays text. |
| `PERCENTRANK`, `COM.MICROSOFT.PERCENTRANK.INC`, `COM.MICROSOFT.PERCENTRANK.EXC` | Scalar value and precision. Default precision is three significant digits. Round explicit precision down, then require at least one. Interpolates between distinct neighbors, uses the first exact tie and gives 1 for a singleton match. |
| `GEOMEAN`, `HARMEAN` | `LET` checks errors before the domain. Requires at least one number. Direct text gives `#VALUE!`. `GEOMEAN` accepts nonnegative values and gives zero if any is zero. `HARMEAN` requires positive samples and scales reciprocals. |
| `TRIMMEAN` | Also accepts contiguous sheet spans and trims equally at both ends. `LET` validates the scalar cutoff in [0, 1) before reading the sample. Cross-sheet unions use `TOCOL` and `VSTACK`. Stacks over the XLSX row limit and 3-D union members require loss permission. |
| `STDEV`, `VAR`, `STDEVP`, `VARP` | Nonempty arguments. Sample variants use `n-1` with at least two numbers. Population variants use `n` with at least one number and return zero for a singleton. |
| `AVEDEV`, `DEVSQ` | Mean absolute and summed squared deviations from the mean, respectively. Use population sample and coercion rules and return zero for a singleton. |
| `STDEVA`, `STDEVPA`, `VARA`, `VARPA`, `AVERAGEA`, `MINA`, `MAXA` | Use the A-function text and logical rules above. |
| `SKEW`, `SKEWP`, `KURT` | Sample and population skewness need three or more numbers, adjusted excess kurtosis four or more. `SKEWP` maps to `SKEW.P`. Excel gives `#DIV/0!` for inadequate counts or zero spread. |

Conversion retains saved caches. Calc can include referenced logicals, reject
direct numeric text, return zero for empty deviations, give `#VALUE!` for invalid
`SMALL` or `LARGE` ranks and lose precision on nearby large values. Excel can
round large midpoints or overflow finite results. Editors can also differ on
empty samples and zero spread.

Paired statistics and t, F and chi-square tests require loss permission for explicit
unions and sheet spans. Paired regression and correlation normally give `#N/A` on
a shape mismatch. Depreciation slices and `SUMX` give `#VALUE!` instead. Rectangular
constants are supported by `SUMX`. Blank or text pairs are skipped and logicals count
as 1/0 in depreciation slices, `SUMX2MY2` and `SUMX2PY2`. `SUMXMY2` uses editor
numeric-text coercion before squaring differences.

| Functions | Sample and error rules |
| --- | --- |
| `CORREL`, `PEARSON`, `COVAR`, `SLOPE`, `INTERCEPT`, `RSQ`, `FORECAST`, `STEYX` | Correlation, population covariance and regression. Both dimensions must match. `FORECAST` needs a scalar prediction. Live depreciation slices give `#VALUE!` for empty samples or fewer than three `STEYX` pairs. |
| `TREND`, `GROWTH` | With loss permission, keep one linear or exponential prediction over two equal-height direct local column ranges. The prediction is a direct local cell or numeric literal. Omit the intercept flag or supply a logical literal. The native fit can differ by editor for singular or nonnumeric data. After deleting a training range, XLSX retains `#REF!` while Calc can reopen the ODS with `Err:502`. |
| `LINEST`, `LOGEST` | With loss permission, retain one authored coefficient row, or an exact five-row statistics block with `TRUE()`. Up to 64 slopes or exponential bases appear in reverse predictor order, followed by the constant. Use a direct local response row or column and a predictor rectangle with the same observation count on that axis. An omitted or empty predictor uses `1..n`. The intercept defaults to `TRUE()` and accepts logical literals. Fit and deleted-range errors can differ between editors. |
| `TTEST`, `COM.MICROSOFT.T.TEST` | One- or two-tailed paired, pooled or Welch tests with approximate flooring of scalar selectors. Unpaired samples can have different shapes. Matching paired ranges skip a pair with a missing member, including errors in its partner. |
| `FTEST`, `COM.MICROSOFT.F.TEST` | Two-tailed equal-variance test over independently shaped rectangles. Each sample needs at least two values and positive variance, or gives `#VALUE!`. Variance overflow gives `#NUM!`. Scaling retains subnormal variances. |
| `LEGACY.CHITEST`, `COM.MICROSOFT.CHISQ.TEST` | Right-tail test for paired actual and expected frequencies in matching rectangles. Shape sets degrees of freedom. Skip pairs with a blank member. Text gives `#VALUE!` and zero expected frequencies give `#DIV/0!`. Logical values count as 1/0. Scaling handles subnormal squared differences and expected literals. A finite statistic gives zero when the probability underflows. |
| `ZTEST`, `COM.MICROSOFT.Z.TEST` | One-sided upper tail. At least two numbers, including every union occurrence. Omitted population deviation uses the positive sample estimate. Empty or nonpositive supplied deviation gives `#VALUE!`. Direct and absolute named spans follow sheet insertion and removal. Excel needs three-dimensional `HSTACK`. |

T, F and Z tests skip text and blanks and count logicals as 1/0. Z-test scaling
protects mean and variance from overflow and underflow. Direct upper-tail evaluation retains small probabilities.
With a small supplied deviation, exact signed accumulation retains cancellation remainders.
Packed array and formula limits can force scaled summation. Calc uses ranked retrieval.
Excel rounds subnormal worksheet values to zero.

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

**Matching.** Text criteria and lookup keys compare whole cells without regard
to case. Logicals become `TRUE` or `FALSE`. Number-to-text conversion and
Unicode case folding (such as `ß` to `ss`) can vary by editor.

| Source mode | Text criteria and keys |
| --- | --- |
| Default ODF regex | Escaped punctuation is literal. Regex operators in criteria require loss permission. |
| Literal | Punctuation is literal. |
| Wildcard | Editable keys support `*`, `?`, `~*`, `~?`, `~~`. Active wildcards in criteria require **Microsoft 365** or equivalent `REGEXTEST` support. |

Regex lookup matches whole nonblank cells and needs Microsoft 365 regex
functions and an authored pattern or choice of patterns. Unsupported ICU
syntax and arbitrary editable regex keys require loss permission.

**Conditional aggregates.** Explicit ranges support numeric and logical
literals, numeric comparisons, empty strings and whole-cell text equality
or inequality. Names and validation helpers need fixed sheets and axes.
Single-cell arrays distinguish numbers, text, logicals, blanks and errors.
Standalone `COUNTIF` with literal criteria over a direct bounded local area
keeps `#REF!` when the entire area is deleted, provided the reference check fits
the XLSX formula limits. A live area with no matches still gives zero.

| Functions | Range and result rules |
| --- | --- |
| `COUNTIF`, `SUMIF`, `AVERAGEIF` | `SUMIF` and `AVERAGEIF` default to the criteria range. Explicit value ranges take the criteria dimensions from their top-left cell, clipped to the grid. |
| `COUNTIFS`, `SUMIFS`, `AVERAGEIFS`, `COM.MICROSOFT.MINIFS`, `COM.MICROSOFT.MAXIFS` | AND up to 127 pairs over ranges of equal shape. |
| Conditional averages | Skip blanks, text and logicals (Calc can count logicals). Selected errors propagate. No numbers gives `#DIV/0!`. `LET` shares the match mask. |
| `MINIFS`, `MAXIFS` | Skip blanks and text, count logicals as 1/0, and propagate selected errors. Return zero when no number or logical matches. |

Standalone `COUNTIF` and `SUMIF` also accept `"<"`, `"<="`, `">"` or `">="`
concatenated with `N` of a live cell over a direct column vector. `SUMIF` needs
an explicit value vector of equal height. Blank and text thresholds become
zero. The comparison preserves Calc's rendered precision, including the upper
finite scientific decade, and uses approximate comparison outside the exact
integer case below 2^53. Excel can flush subnormal inputs to zero. Other
dynamic criteria, locale-dependent criteria coercion, tilde escapes outside
the listed forms, ordered text criteria and 3-D ranges require loss permission.

With loss permission, standalone `COUNTIF` and `SUMIF` can use one editable
local criterion cell in whole-cell wildcard mode. Criteria and explicit sum
areas must be bounded and local. The explicit sum area must match the criteria
area's shape. The native functions read the current criterion and apply the
editor's matching and coercion rules. A removed reference gives `#REF!`. Calc
can reopen an ODS with `Err:504` after a `SUMIF` input range is deleted.

With loss permission, standalone `COUNTIFS`, `SUMIFS`, and the two Calc extrema aliases keep one
such live ordered criterion and one numeric literal criterion over equal-height direct local column ranges. The XLSX formula
retains `#REF!` for a deleted criteria range. Calc can reopen the ODS with `Err:504` for that range.
Strict conversion refuses this mapping.

**Database functions.** `DSUM`, `DCOUNT`, `DCOUNTA`, `DAVERAGE`, `DMIN`, `DMAX`,
`DPRODUCT`, `DGET`, `DVAR`, `DVARP`, `DSTDEV` and `DSTDEVP` use editable
database and criteria rectangles in literal and wildcard modes, with numeric
or header-text fields. Criteria use headers and up to 16,384 condition cells,
AND within rows and OR across populated rows, including inserted rows.
Headers alone or an empty condition area match all records.

Ranges accept fixed workbook or sheet-local names, aliases, authored database
range names and named reference expressions. Inline and named `OFFSET`,
`IF`, `CHOOSE` and `INDEX` return ranges. `IF` accepts an `NA()` branch.
`INDEX` uses scalar positions to select among same-sheet areas. Named
`CHOOSE` and `INDEX` can read cells on a very hidden sheet. Caller-relative positions
accept `NORMDIST`, `NORMINV`, `LEGACY.NORMSDIST`, `LEGACY.NORMSINV`,
`LOGNORMDIST`, `LOGINV`, `EXPONDIST`, `WEIBULL`, `PHI`, `GAUSS`, `ERF`, `ERFC`,
`STANDARDIZE`, `MOD`, `POWER`, `^`, `SQRT`, `LN`, `LOG10`, `LOG`, `ASIN`, `ACOS`,
`EXP`, corresponding producer aliases and supported native scalar formulas.
Scalar `IF` accepts all six comparisons of those results, cells or numeric
literals, plus case-sensitive equality and inequality between cells. `AND`,
`OR` and `NOT` accept numeric predicates, and `AND` and `OR` also accept direct
cells. `IFNA` catches `#N/A` in positions and predicates. Short caller-sheet
addresses can keep long positions within XLSX limits. Out-of-grid relative
positions give reference errors.

| Functions | Sample and result rules |
| --- | --- |
| Numeric reductions | Use numbers, count logicals as 1/0 and propagate selected field errors. With no numbers or logicals, `DAVERAGE`, variance and standard deviation give `#DIV/0!`. Sums, products and extrema give zero. Sample variance and deviation need two values. Excel flushes subnormal results to zero. |
| `DCOUNT`, `DCOUNTA` | Count all matches if the field is omitted, its index rounds to zero, or it repeats the database rectangle (aliases included). Other multi-cell named fields give an argument error. `DCOUNTA` counts nonblank cells, including empty formula results. |
| `DGET` | Returns one matching field, including text, logicals and errors, and can return a value in a defined expression. No match or a selected physical blank gives `#VALUE!`. Multiple matches give `#NUM!` even with blank fields. |

Database recalculation needs current array functions. Naming a complex
`OFFSET` range can keep a composed call within the formula limit. Regex criteria
require loss permission. Calc's
XLSX import can lose literal empty text and embedded line feeds, changing
matches and nonblank counts.

**Lookups.** Bounded ranges accept absolute range names. Sheet-local names
shadow workbook names, and a qualifier selects its sheet's name. Numeric and
logical keys share a match class. Exact lookup accepts literal and referenced
text, including simple numeric and logical strings. Format-dependent text
and locale-specific casing can vary by editor.

| Lookup | Qualified operands and behavior |
| --- | --- |
| Exact `MATCH`, `VLOOKUP`, `HLOOKUP` | `0`, `FALSE()` or an empty final slot selects exact mode over bounded rectangles. After edits `MATCH` needs a row, column or cell. Literal and wildcard modes accept live scalar keys and fixed single-cell names. Text keys search the input text of nonblank cells, including numbers and errors. |
| Sorted `MATCH`, `VLOOKUP`, `HLOOKUP` | Sorted numeric ranges with numeric or logical scalar keys, including `N(A1)` and other supported expressions. `MATCH` uses ascending order for `1` or omission and descending order for `-1`. `VLOOKUP` and `HLOOKUP` use ascending order for `TRUE()`, nonzero numeric literals or omission. |
| Legacy modes and result indexes | With numeric or logical keys, modes accept scalar cells, fixed single-cell names and scalar expressions, including numeric text and Boolean spellings. `VLOOKUP` and `HLOOKUP` floor scalar result indexes, check live dimensions with `LET` and use editor numeric-text coercion. Multi-cell indexes require loss permission. |
| `LOOKUP` | Scalar numeric or logical keys over ascending ranges. Search the first column of square or tall tables and the first row of wide tables. Omission uses the opposite edge for results. An empty third argument supplies one zero. Explicit vectors can extend within the sheet. Explicit named result vectors follow edits through volatile `OFFSET`. A direct text result passed to `SUM` gives `#VALUE!`. |
| `COM.MICROSOFT.XMATCH`, `COM.MICROSOFT.XLOOKUP` | Scalar keys, bounded vectors and fixed single-cell names for keys and fallbacks. Forward and reverse searches support exact, nearest, wildcard and regex modes. Exact and nearest searches also support binary search on sorted keys. A blank key searches empty text. An omitted `XLOOKUP` key searches blank cells. `XLOOKUP` uses zero for an error-valued key cell to decide between the key error and the fallback. |
| `XLOOKUP` array results | Authored arrays return rows or columns matching the search axis within bounded ranges. A single search cell uses the vertical axis. Multi-value results convert logicals to numbers. Numeric reduction keys may run more than once. |

`MATCH` truncates modes toward zero. For nearest `XMATCH` and `XLOOKUP`,
linear search considers the key's match class
and physical blanks. A later blank can beat the nearest value. Binary search
skips blanks and can still scan the vector. Collation governs text order.
Calc 26.8 can miss keys or exceed the nearest-match bound in horizontal binary
search. Computed keys outside mapped numeric reductions use native exact or
nearest behavior.

`VLOOKUP` and `HLOOKUP` return logicals as numbers. Excel can display selected
blanks as empty text in standalone results or conditional branches. Type
checks and arithmetic can distinguish those blanks from formula-produced
empty text.

Loss permission is required for Calc-locale sorted text in `LOOKUP`, `MATCH`,
`VLOOKUP` and `HLOOKUP`, as well as whole axes, 3-D areas, named lookup
definitions and unqualified literal criteria. It also covers `LOOKUP`
extensions of single-cell results or across sheet edges, where Calc and
OpenFormula disagree.

**Text positions.** `LEN`, `LEFT`, `RIGHT`, `MID`, `REPLACE`, `FIND` and `SEARCH`
request Excel Compatibility Version 2 to count supplementary characters once.
Older Excel can count them twice.

| Function | Scalar profiles and editor limits |
| --- | --- |
| `SEARCH` | Needle, subject and optional start. Literal mode escapes live wildcards, wildcard mode uses the criteria tokens, and regex mode accepts literals and whole `\Q…\E` quotations. Other regex requires loss permission. Direct-cell literal and wildcard calls check start, subject and needle in that order. Starts accept logical text. |
| Direct-cell `SEARCH` positions | Read an explicit UTF-16 start and return a character position, including after Calc resave. In wildcard mode an intact supplementary pair is one character and a start inside it leaves one wildcard-matchable unit. Needs Microsoft 365 Excel with `LET`, `SEQUENCE`, `MAP` and `SCAN`. Supplementary wildcard matching also needs `REGEXREPLACE`, `REGEXTEST` and `REGEXEXTRACT`. |
| `FIND` | One-based, case-sensitive literal search. An empty needle gives `#VALUE!`. Logical values in text arguments become `1` or `0`. Authored arrays apply these rules per position. |
| Scalar `FIND` positions | Direct cells or literals preserve an explicit UTF-16 start and return character positions. Omitted starts and literal starts truncating to one preserve positions after loss of the compatibility flag, using `LET` and `SEQUENCE` for width-two calculation. A whole-cell `IFERROR` also supports `FIND` on two direct cells with an omitted or direct-cell start and a numeric literal fallback. |

Empty or BMP-only subjects, wildcard patterns above 4,679 units measured by
Excel’s `LEN`, and formulas exceeding the generated size or nesting bound use
native `SEARCH`. Case folding can vary by editor.

### Defined names and saved results

Names are case-insensitive within workbook or worksheet scope. Use letters, digits and underscores
up to 255 characters and avoid native references and reserved names. Duplicates in one scope fail.
Unprefixed expressions use OpenFormula with an optional leading `=`.

Relative names rebase from an existing sheet and cell. Fixed sheet qualifiers stay fixed, and
omitted qualifiers follow the caller. Reference-form `INDEX` supports cells, rectangles and whole
axes. Guarded `INDEX` and `OFFSET` return `#REF!` if relative coordinates leave the grid.
Relative sheet displacement and relative 3-D areas are unsupported.

`OFFSET` anchors can be local or workbook names, including forward references. A hidden worksheet
can preserve a shadowed workbook name while keeping authored sheet counts and indices. Ambiguous
workbook fallback from an explicitly qualified sheet and dependencies on omitted anchors require
loss permission to drop the affected definitions.

Caches preserve numbers, Booleans, strings, empty and missing states. Rich strings require loss
permission. Formulas request automatic full recalculation. Calc's `AutoCalculate` manual mode
clears load, full and save requests. Forced formulas still set the cell calculate flag.
`calcext:value-type="error"` uses the nonempty scalar `office:string-value` or the cell paragraph.
Lossy conversion maps `Err:502`, `Err:504`, `Err:508`–`Err:511` and `Err:522` to
`#VALUE!`, `Err:518` to `#N/A`, and `#ADDIN?`/`#MACRO?` to `#NAME?`, with diagnostics.
Unrecognized error tokens fail.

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
pixels or resolving resources. The first supported alternative wins. SVG uses
Office 2019+ binding and the first subsequent PNG/JPEG fallback, if supplied.
Older editors may omit SVG-only pictures.

Sheet frames use absolute anchors and cell frames use one or two cell anchors.
Explicit endpoints override extents. Repeats shift relative axes and get unique
IDs. Stack ties follow source order. Names, alt text and inherited mirrors
survive. With loss permission, missing geometry uses raster dimensions and
aspect ratio or omits an SVG-only frame.

Inherited opacity supports resets and multiplies pixel alpha from 0 to 100% in 0.001% steps.
PNG/JPEG with physical density and no EXIF keep signed crops to 0.001% of source
size. `fo:clip="auto"` resets. Empty crops fail. SVG, EXIF or missing density need
loss permission to drop crops. Fixed absolute pictures on LTR sheets keep
ordered translations and rotations. Other anchors, groups, scaling and shear
need loss permission for transforms. External images, unsupported embedded
objects and picture links also need it. Missing members and malformed containers fail.

Raster defaults are standard color mode, 100% gamma, zero brightness, contrast
and channel adjustments, and disabled inversion. Active adjustments need loss
permission. A fixed-size ungrouped sheet picture can approximate a watermark with
editable brightness and contrast under that policy. It keeps its opaque 8-bit RGB
PNG bytes and needs a direct automatic style with no parent or conflicting effects,
full opacity, and no ancillary chunks, interlace, crop or transform.

### Shapes and groups

Groups with positive extents retain nesting, order, geometry and metadata.
The whole group uses a sheet, fixed-cell or resizing-cell anchor. Empty or
collapsed groups, group effects and independent child anchors require loss permission.

Editable primitives include plain and circular-corner rectangles, circles,
ellipses and straight lines. Center/radius and bounding boxes are supported.
Bounds round to EMUs, including explicit zero sizes and negative positions. Shapes share picture
anchors and repeats. Solid or absent fills and strokes retain RGB, opacity
and width. Unqualified default paint and elliptical corners require loss
permission. Excel retains editable corner guides. Calc can render them differently.

Open arcs, chords and sectors need both angles in degrees, grads or radians.
Missing angles require loss permission and omission of the shape and label.
Distinct endpoints that collapse at 1/60000 degree and known collapsed bounds
fail with `UnsupportedInput`. Equal endpoints give zero sweep. Native guides
retain the ellipse when resized unequally along its axes.

Polygons, polylines and SVG paths keep editable contours and view-box scaling.
Paths support absolute and relative moves, lines, cubic and quadratic curves,
smooth reflection and closure. Unrepresentable coordinate precision fails.
An untransformed standalone worksheet path with an absolute anchor can contain
one or two elliptical arcs between cardinal points on axis-aligned ellipses,
with positive radii and a view box tight to the entire single contour. The contour may
include straight segments and a final close. Open contours require an explicit
no-fill style. Signed sweeps and the following line geometry remain native
through whole-shape moves and resizes. Calc also retains tested tail-point and
radius edits in a two-arc path.
Regular polygons and stars retain corner count, concavity and signed sharpness
on a 2^30-unit axis grid. Degenerate models require loss permission.
Round, bevel and miter joins and butt, round and square caps inherit. The miter
limit is four. Deprecated or unspecified joins require loss permission. A
zero view box requires loss permission to omit the path. Viewports can scale to a native
dimension of at most 2,147,483,647. Other elliptical path arcs, mixed open and
closed filled paths, empty paths and path groups are unsupported.

Labels preserve styled paragraphs, supported script fonts, spaces, tabs,
breaks, alignment and insets. `fo:wrap-option` inherits and resets even in empty shapes. Graphic
and paragraph styles retain `style:punctuation-wrap`, including empty insertion.
The punctuation policy needs loss permission in cells, notes and print stories.
Calc can drop wrapping on save.
Automatic color uses a warned fixed-color fallback. Text links and unsupported
layout or paint effects require loss permission.

Shape flow can be horizontal LTR/RTL, Asian vertical (`tb-rl`/`tb`, `tb-lr`)
or sideways. Paragraph direction controls start/end alignment. `page` uses
the shape or anchor. Uniform vertical paragraphs can supply missing body
orientation. Mixed orientations and automatic editing-time direction require
loss permission. Unsupported direction in cells, notes and print stories is
diagnosed. Calc can misrender Mongolian text and drop horizontal column direction.

Shapes retain up to 32 editable left, center or right tab stops per paragraph,
with inheritance and resets. A positive physical default interval from a direct
LibreOffice automatic paragraph style stays editable in the single paragraph
of a fixed, sheet-anchored text box, including alongside explicit stops.
Character alignment, leaders and other default-interval settings need loss
permission. Editors can differ beyond the explicit stops. Latin,
East Asian and complex-script run languages inherit and accept span overrides.
Empty insertion keeps one language. Conflicting insertion languages and
language settings in cells, notes or print stories require loss permission.
Automatic line height uses font metrics. Font-independent spacing needs loss
permission. Excel applies explicit pair kerning and resets. Calc can ignore
them on XLSX import. Editable shape labels retain fixed underline colors
for single and double solid lines, including a local return to the text color.
A bold single line also stays editable when it comes from a direct automatic
span style with its own color selector used only in ungrouped worksheet text boxes.
An ordinary fixed-size text box with matching automatic graphic and insertion
styles also retains the bold line, including an explicit ordinary paragraph override.
A named graphic style retains its fixed RGB or text-following bold line through
a single automatic child used only for plain labels in fixed worksheet text boxes.
A solid underline with its own color selector uses a single line when a
direct automatic span or paragraph style, or a child graphic style, omits
the type. Other untyped overrides of inherited double lines can require
loss permission.

Text boxes share shape text, anchors, paint and shadows. They need fixed
dimensions or cell endpoints. Auto-growth uses fixed geometry with a warning.
Linked boxes, nested lists or tables, and size constraints need loss permission.
Calc can drop text-box flags and empty insertion defaults on save.
The decorative flag on an ordinary fixed worksheet text box uses native
accessibility metadata when its automatic graphic style is exclusive to such
boxes. Ordinary false keeps alternative titles and descriptions. Decorative
true with alternative metadata requires loss permission. Excel clears that
metadata when a native shape is marked decorative after opening.

Connectors keep straight lines, orthogonal routes of two to five segments and
open routes of one to four cubics that fit a DrawingML preset. Bends match within
0.01 mm and cubic control points within 0.02 mm per axis. Attachments use matching
side midpoints on ordinary rectangles on the same worksheet. With loss permission,
a single open cubic path outside the presets stays editable as a freeform without
routing or attachments. Other unsupported routes are omitted with a warning.
Unresolved attachments need loss permission and keep the saved route. Excel can
recompute bends after edits. Calc can drop links or drawings on import.

Shape, picture and note shadows inherit visibility, RGB, opacity and signed
physical offsets. Visible shadows need color and both offsets, and hidden shadows
omit inactive parameters. DrawingML uses EMUs and 1/60000 degree. Resizing keeps
the physical offset. Blur is unsupported.

### Charts

Inline and manifest-declared charts remain editable. Values and series names can bind to any
authored worksheet. Plots include hidden cells by default and can exclude them. Errors stay in their cells.

Manifest-declared bars, columns, automatic lines, areas, scatter and radar charts, and single-series
clockwise pies or doughnuts can use an editable chart-local table. Categories and series names use text literals.
Values use General numeric literals. Qualified ranges use dotted endpoints such as
`local-table.A2:.A4`. In a row-oriented table, categories occupy the top row and each series
name starts its row. XLSX retains the bindings and the editor chooses the displayed orientation.

- **Local bars and columns** support automatic horizontal, row-oriented and stacked layouts.
  Automatic clustered plots with column-oriented local data keep sparse value positions when
  the blank policy explicitly leaves gaps. Stacks require explicit zero handling and preserve
  sparse value positions.
- **Local scatter charts** use automatic layout and independent unlinked numeric axes.
  Each axis supports General or default and en-US formats with one required integer digit and
  fixed decimal or percentage precision, such as `0.00` and `0.0%`. Explicit en-US and de-DE decimal
  axes also support thousands grouping with at least one required fractional digit, such as
  `#,##0.00` or `#,##0.0#`. Each series gets an editable name and independent X and Y
  literals from rows or columns, with at least one
  complete numeric pair. Explicit gap, zero and span policies preserve missing coordinates,
  including marker-only series. Generated headings stay implicit.
  With loss permission, opaque straight lines and marker-only series keep native markers.
- **Local lines** use opaque strokes. Unstacked blanks can leave gaps, span or plot as zero.
  Unmarked stacks require explicit zero handling.
  All-zero categories stay at zero and blank slots keep their positions.
  Value axes use General or unlinked default, en-US and en-GB pictures such as `0.00`, `0%` and
  `0.0#%`, with one required integer digit. Unstacked lines also keep explicit en-US and de-DE
  grouped decimals with at least one required fractional digit, such as `#,##0.00` and `#,##0.0#`.
  Making every fractional digit optional requires loss
  permission because the editor can show the decimal separator alone. Plain French and German
  percentage pictures with a required fractional digit also need loss permission for separators.
  With loss permission, solid or qualified dashed series keep native markers.
  Dashes keep one segment or two groups of one or two segments with whole-percentage lengths and
  gaps, with loss permission. Rectangular presets default to flat caps. Either preset shape accepts
  square caps and round caps with gaps above 198% of stroke width. Shared presets become separate strokes.
- **Local radar charts** keep complete category and series data in column-oriented local tables.
  Automatic unmarked line and filled plots with qualified opaque paint need loss permission.
  Values stay editable and the initial spoke order survives conversion.
- **Local areas** use zero for empty cells. Row-oriented stacks require explicit
  `chart:treat-empty-cells="use-zero"`. An all-zero category stays at zero.

Chart-local percentage stacks require nonnegative data, an automatic value range,
20% ticks and an independent `0%` axis. Bars, columns and lines accept the default
or en-US picture. Areas require the default picture.

Local scatter and line markers support square, diamond, circle, cross, plus, up-arrow
and horizontal bar, with equal dimensions in whole points or Calc's equivalent
hundredth-millimeter sizes. Square, diamond and circle point overrides that inherit
series paint keep their index, glyph and size, including in-range repeats. Marker paint
may lag a series color edit or stay fixed.

An automatic chart-space style with only `draw:stroke="none"` removes the outline from the opaque
white background. Chart-local bars, columns and automatic unmarked lines keep an independent wall
with solid RGB fill and no outline. Clustered columns also keep it with qualified manual layout.
Other wall styles and floor paint require loss permission. Charts with local
formulas, formatting, escape-like text, or an unqualified circular direction or
series count require loss permission to omit. External workbooks, replacement images, 3-D plots
and unlisted styles, plot types or metadata also require loss permission. Embedded charts allow
empty style sections and preserve the generator as a workbook application property.

#### Plot types and series

- **Bars and columns** require categories and equally sized values. The automatic plot style sets
  orientation and clustered, stacked or percentage grouping. Percentage takes precedence and
  uses a percent scale.
  The local value-axis style allows 0–500% gap (default 100%) and −100% to 100% overlap in bar
  widths. Other spacing requires loss permission. Blanks leave gaps. Negative values keep series
  paint, which defaults to light blue with black outlines. Rectangular categories keep editable
  levels when every value series uses one direction and matches their point count.
- **Areas** use categories at tick marks, solid fills and outlines, and overlapping, stacked or
  percentage grouping. Blanks default to zero, with gaps allowed in overlapping areas. Rotation,
  gaps in stacks and connecting across blanks require loss permission.
- **Lines and XY scatter** accept unequal lengths. Lines can number categories implicitly. Scatter
  uses numeric axes and separate X and Y ranges, with optional reuse of the first X range. Unstacked
  lines and scatter allow gaps, connections or zeros for blanks, defaulting to gaps and connections
  respectively. Stacked and percentage lines require `chart:treat-empty-cells="use-zero"`. With
  loss permission, other stack policies use zero and rotated lines keep horizontal categories.
- **Column and line combinations** keep ranges, paint and markers for clustered or stacked columns
  followed by ordinary lines. Series can name the primary value axis. Secondary lines have their
  own scaling, ticks, title and format, and share the primary categories and direction through a
  hidden category axis. Both value axes can share one live rectangular category range for clustered
  columns and lines with one direction and matching point counts. Loss permission omits the chart
  for hierarchical categories with stacks, horizontal plots, percentage stacks or interleaving.
  Automatic clustered columns followed by unmarked lines can use one complete column-oriented
  chart-local table. Both value axes keep independent scales and number formats. Series stay
  editable apart from the worksheet.
- **Radar** requires categories and equally sized values. It keeps solid outlines, filled-radar paint
  and opacity, marker and point overrides, and independent axis directions. Blanks allow gaps, zero
  or spans. Stacks and axis titles require loss permission.
- **2-D bubbles** require equally sized X, Y and size ranges, and later series can reuse the first
  domains. Bubbles need both coordinates and a positive size. Solid fills and outlines survive.
  Separate categories, labels, point paint and alternate blank policies require loss permission.
- **Pies and doughnuts** use optional categories, gaps for blanks and one value range per pie or
  ring, including Calc's `chart:circle` series in `chart:ring` plots. Automatic styles set holes
  from 10 to 90 whole percent. The default is one band's width rounded to a whole percent.
  Defaults below 10% require loss permission. Slices run clockwise and ring direction selects the
  outside series. Angles accept degrees, gradians and radians. Explicit counterclockwise direction
  requires loss permission. Fractional degrees round to the nearest degree with loss permission,
  clockwise at a tie.

Cartesian strokes keep solid RGB, width, opacity and no stroke. Bars and columns also keep solid
fill, opacity and no fill. Strokes default to hairlines and connecting lines to blue. Complex fills
and dashes require loss permission.

Line and scatter markers default to hidden. Plot, series or point styles select named or automatic
symbols, and points can hide or recolor them. Active markers inherit series stroke color and take
whole-point sizes from 2 to 72. Unequal dimensions, rounding, unsupported glyphs and image markers
require loss permission. Markers are independent of lines. A series `chart:lines` flag overrides
the scatter plot flag and graphic stroke visibility. Default lines and unit-resolution splines use
straight segments in chart-local and worksheet-linked plots. With loss permission, other plot
splines use native smoothing and steps become straight. Line-plot visibility flags and series-local
interpolation also require loss permission.

Circular series and point paint keep solid RGB, opacity, absolute outline width and explicit no fill
or stroke. Points inherit unspecified series paint, including no fill. Automatic slices use theme
colors. Repeated points keep their indices. Offsets allow 0–100 whole percent, including zero
overrides. Larger offsets or styled points outside the range require loss permission. Calc renders
multi-ring offsets on the outer ring.

#### Axes and layout

- **Scales and crossings.** Cartesian axes retain direction and start, end or numeric crossings.
  Editors can clip crossings to the plotted range. Linear and base-10 log scales keep independent
  finite endpoints, including fractional percentages, and leave missing endpoints automatic.
  Non-finite endpoints, nonpositive log endpoints, equal or inverted bounds and numeric scaling
  on category axes require loss permission.
- **Formats and tick labels.** Numeric axes keep chart-local number, currency and percentage
  formats or live worksheet linkage. The plot supplies linked percentage scales. Category and
  temporal formats require loss permission, as does replacing an incompatible fixed format with
  linkage. Visible labels sit near the axis or outside either end of the perpendicular scale,
  including reversed scales. Bars and columns hide labels by default. With loss permission,
  `near-axis-other-side` uses the usual side and hidden labels drop alternate positions. Orientation
  survives hiding. Whole turns normalize and rotations within ±90° round to 1/60000 degree.
  Larger rotations use the default with loss permission. Stacked labels keep their direction and
  any nonzero rotation requires loss permission.
- **Gridlines and ticks.** Cartesian axes retain major and minor grids and inward, outward,
  crossing or absent ticks. Scatter keeps both major grids. Gridlines keep solid RGB, width,
  opacity or no stroke. Dashes become solid and detached ticks move to the axis with loss
  permission. Linear numeric axes keep fixed major intervals and derive minor intervals from
  the minor divisor. A divisor with automatic major spacing and fixed category or log intervals
  use automatic spacing with loss permission.
- **Layout.** Automatic layout ignores cached geometry and stays available with loss permission
  for partial or out-of-viewport manual rectangles. A complete rectangle inside the viewport maps
  to native layout. The inner `chart:coordinate-region` overrides the outer `chart:plot-area`.
  Four legend positions and drawing anchors survive.

Styled legends dock at the bottom or right. Use only opaque solid RGB fill and solid RGB outline
with an absolute width from half an EMU before rounding through 22 inches. Set absent paint to `none`.

| Data and plot | Legend paint | Layout and blanks |
| --- | --- | --- |
| Worksheet-linked unstacked line | Fill, outline or both | Automatic or qualified manual |
| Worksheet-linked clustered columns | Both | Automatic or qualified manual |
| Worksheet-linked XY scatter, bubble, or unstacked, stacked and percentage-stacked areas | Both | Automatic |
| Worksheet-linked stacked or percentage-stacked line | Both | Automatic with explicit zero for blanks |
| Worksheet-linked horizontal clustered, stacked or percentage-stacked bars | Both | Automatic |
| Worksheet-linked filled radar, unmarked radar lines or marker-only radar | Both | Automatic with gaps and no point overrides |
| Chart-local clustered columns, unstacked or row-oriented stacked areas, or single-series clockwise pie or doughnut | Both | Automatic |
| Chart-local clustered columns followed by unmarked lines | Both | Automatic |

Automatic Calc legends on chart-local combinations keep one explicit point size shared across
scripts. A conflicting expansion direction requires loss permission. Pinned Calc can reverse the
radar category axis when it reopens its XLSX save.

#### Labels, trendlines and error bars

- **Data labels** use native placement and can show linked values, categories, series names, legend
  keys and circular percentages. Series and points override visibility and plain-text separators.
  Value-only and percentage-only labels keep compatible local or linked formats, including point
  overrides. Showing both numbers uses default formats and requires loss permission for authored
  formats. Plain captions replace automatic labels. Repeated and series captions become editable
  point text for the current range. Paired relative Calc offsets of −1 to 1 survive. Absolute positions,
  rich formatting and dynamic fields require loss permission.
- **Titles** on the chart or Cartesian axes accept one plain paragraph or one cell link, which
  Calc can display as saved text alone. Multiple linked cells omit the title with loss permission.
  Styling and manual placement also require loss permission.
- **Trendlines** on scatter and unstacked lines, bars and columns keep editable linear, polynomial
  (degree 2–6), logarithmic, exponential, power and preceding-window moving averages where applicable.
  Periods are 2–255 and shorter than the series. Solid strokes, applicable forced intercepts, automatic
  equations and R² captions, and nonnegative scatter forecasts survive. Other averaging placements,
  custom or styled equations and legacy regression settings require loss permission.
- **Error bars** cover X and Y on scatter and the value axis on unstacked lines, bars and columns.
  Each direction can use a worksheet vector matching that axis length. Fixed and percentage bars use
  one finite nonnegative magnitude for all enabled directions. Solid strokes and end caps stay editable.
  Standard deviation and standard error use the editor's statistic with loss permission. Asymmetric
  fixed values, variance, maximum-value margins and plot or series error settings also require it.

### Notes

Legacy Excel notes retain authors, Unicode rich text, repeated attachments,
physical boxes, visibility, alignment and shadows alongside values and pictures.
Author names over 65,535 Unicode characters fail under both conversion policies.
Dates, initials, ranges, lists, links, unmapped geometry or effects, and multiple
notes per cell need loss permission. Only the first note in a cell survives.

Active black solid outlines keep explicit positive widths. Nonblack solid outlines,
including an inherited color or the default solid stroke, need loss permission and
use Excel's default outline color. Authored stroke opacity has a separate diagnostic.
Disabled outlines survive independently of note visibility and shadows. VML shadows
use Cartesian points and Excel rounds their opacity to a 16-bit fraction. Calc can
ignore them.

Solid backgrounds keep RGB at 0%, 25%, 50%, 75% or 100% opacity. A bound style
can inherit RGB from the graphic family default. Unbound notes use the Excel fill.
Disabled backgrounds and unqualified opacities use the default fill with loss permission.

Text can align to the top, center or bottom. Vertical justification retains the
native setting with loss permission. Positive text padding on a bound note uses
default native insets under that policy. Fixed height and automatic width also
require loss permission and keep the saved dimensions. Text edits may grow the note
vertically.

## Validation and filters

### Validation

Whole, decimal, date, time and text-length rules cover filled, blank, repeated and
covered cells. They support six comparisons, inclusive between and not-between.
Plain messages, prompt-only rules, dropdowns and stop, warning and information
actions survive. Defaults allow blanks and hide prompts and errors. Saved values
and caches can retain invalid entries.

| Rule | Supported inputs and limits |
| --- | --- |
| Literal bounds | Decimals keep XML spelling. Date bounds start at serial 61 for the 1900 epoch. In qualified 1904 workbooks, comparisons start at serial 0 and complete literal intervals can use a first-day fraction or explicitly signed midnight. Bare zero in an interval can represent an omitted bound in Calc. |
| Literal lists | Used lists get collision-free names and very hidden sheets. They preserve order, duplicates, empty and formula-like text, punctuation and Unicode. Limits are 1,048,576 items and 32,767 UTF-16 units per item. |
| Live bounds | One cell, supported name or scalar expression. Date expressions and rolling times need the default epoch. Date expressions rebase local references in either bound order. Excel can store edited January/February 1900 dates as numbers. Readers differ on errors and name edits. Multi-cell, standalone text and array bounds need loss permission. |
| Custom | Scalar `is-true-formula` treats zero as false and other numbers as true. Errors reject input. Editors coerce text. Expressions handle blanks and blank-only rules with `allowBlank` off. Pinned Calc can reject allowed blanks and some caller-sheet names. |

In default-calendar Calc workbooks with automatic A1-compatible calculation, DATE
intervals with two explicit sheet-qualified absolute cell bounds apply the blank policy
at each recipient through copies and reopening. The workbook's mapped DATE interval
declarations must use fixed sheet-qualified cells or numeric literals as bounds.

In qualified 1904 workbooks, numeric DATE comparisons keep the denied-blank check on each
recipient, including in groups. All six comparisons accept one explicit, sheet-qualified
absolute cell. Grouped and single-cell intervals keep the blank check on each recipient,
including after copies and insertions, when both bounds are such cells or one bound is
such a cell and the other is a decimal literal of at least 1. Both bound orders and blank
policies fit this profile within the 255-character native validation formula limit.
Intervals also accept two literals at least 1 when blanks are denied.
First-day intervals accept either bound order and blank policy, including grouped rules.
A first-day literal can pair with another literal or an explicit, sheet-qualified absolute cell.
Calc preserves `+0` and `-0` as explicit midnight bounds.
Calc DATE intervals can pair a sheet-qualified absolute cell with a fully relative
adjacent cell on the recipient's row. This applies to automatic calculation in Calc A1-compatible
mode, for a single cell or single-column group with a declared base after the first row and column.
The relative bound follows edits to its authored worksheet and copies of the rule.
A workbook with a mixed DATE interval declared with a fully relative bound on a different row
keeps the previous single-cell mapping.
All six Calc 1904 DATE comparisons can use an explicit same-sheet relative or mixed cell
at their declared singleton base. The relative axes follow independent worksheet edits.
A singleton `>=` rule with an explicit relative bound outside this profile requires loss permission.

Single-cell date or time comparisons with a fully absolute local bound use the
native flag for allowed blanks. The following relative rules follow copies within
or across sheets and persist after reopening.

- A failing computed date bound such as `DATEVALUE([.B1])` counts as zero when an
  interval disallows blanks and pairs it with a direct fully relative cell, in either order.
- Single-cell time comparisons and intervals with fully relative local bounds qualify,
  including bounds on other rows. An interval can pair a relative bound with a literal
  within native formula limits.
- Grouped time intervals qualify for copy tracking with two fully relative same-row bounds.

Grouped TIME and default-calendar DATE intervals track row and column insertions
with automatic calculation, two fully relative bounds and the first group cell
on the authored sheet as the base.

| Bound locations and group shape | `between` | `notBetween` |
| --- | --- | --- |
| Above-left and below-right of a multi-row group | Either blank policy | Blanks allowed |
| Both above a multi-row group in the caller's column | Blanks allowed | Blanks disallowed |
| Opposite sides of the base column, on its row, in a multi-column group | Blanks allowed | — |
| Same row and opposite sides, one column across multiple rows, TIME only | Either blank policy | — |

Tracked group bounds treat blanks and errors as zero, reject numeric entries
against text bounds, and retain fractional DATE days. Editors can differ on text
and errors. Excel can reject error-valued entries that Calc accepts.

With automatic calculation, two mixed-reference single-cell DATE or TIME rules
follow the destination sheet on copy. Less-than fixes the local row, uses the caller's
column and rejects numbers against text bounds. Greater-than-or-equal fixes the local
column, uses the caller's row and treats `#N/A` bounds as zero. Other mixed offsets use
native references.

A live list uses one area or supported name, including relative, whole-axis
and cross-sheet references. Cells and vectors use inline ranges when they fit.
Unqualified areas follow the caller. Names resolve on the base sheet with
caller coordinates. The base defaults to A1 on the first source sheet and must
identify an existing cell and sheet when explicit. Undefined names and sheets
stay unresolved. Named sources with blanks can bypass Excel membership checks.
Relative sheet displacement and multi-sheet areas require loss permission.

| List source | Binding and copy behavior |
| --- | --- |
| Hidden absolute sources | Direct absolute vectors accept ODF `none` or Calc `no` with producer metadata. With blanks disallowed, Calc `no` covers unshadowed workbook names for direct absolute cells and vectors. Fully absolute rectangles with an explicit source sheet, unshadowed workbook names, and worksheet-local bindings including one-hop aliases use the lossy projection below. |
| Hidden caller-row or caller-column vectors | Calc `no` with blanks disallowed follows the caller along an implicit local span with fixed columns or rows. Edits to the fixed-axis band and deletion follow the original sheet. For a caller-row vector, an active shown list with the same original column band requires loss permission and keeps both direct ranges. |
| Inline `TRANSPOSE` with producer Calc `no` | One direct absolute row or column of at least two cells. With an explicit base and blanks disallowed, fixed absolute rectangles on an explicit worksheet use the lossy projection below. Showing the list later can expose different item order and captions. |
| Rectangles | Automatic calculation and `TOCOL` flatten values in row order into one hidden-sheet column. Dropdowns display numbers in General. Copies of direct caller-sheet lists need destination coverage. Explicit sources stay fixed, and computed lists can keep the original sheet. |
| Fixed rectangles with loss permission | Tracks insertions in fully absolute rectangles of up to 256 initial cells. Supports absolute workbook or sheet names, unshadowed one-hop workbook aliases and one-hop aliases to direct rectangles in their own sheet scope. Identical direct sources share a projection. Copied names follow range edits or alias rebinding. Other recognized fixed bindings are omitted with a diagnostic. |
| Workbook-named vector with fixed sheet and column | Two relative row endpoints follow each validated row on the source or another binding sheet, including copies within it. Workbook name edits and renames stay live. |
| Workbook-named vector with fixed source row | Two relative column endpoints follow the validated column on copy. Source-row edits stay live in single-sheet workbooks or when one other sheet uses the direct workbook name. Two receiving sheets can share it with distinct rules and bases if the range starts at the caller's column and extends right, including use by direct worksheet `SUM` and scalar `INDEX`. Other shared consumers and aliases use ordinary mapping. |

Excel resizes the rectangular spill to the worksheet row limit. If a tracked
rectangle grows past 256 cells, Calc rejects nonempty entries and follows the
original blank policy. Insertions can affect other projected Calc lists.

`OFFSET` requires one dimension fixed at one. `INDEX`, `IF` and `CHOOSE` return
cells, vectors or caller-relative rectangles. Selector names use the rule's sheet
scope. Relative inputs and `INDEX` positions follow the validated cell.
`OFFSET` anchors and one-axis `INDEX` results can keep live ranges and aliases.
Each selector list, inline `OFFSET` position or size, and computed projected
`INDEX` position can use one `LET` scope. Fixed-sheet relative coordinates in
inline `LET` require loss permission. Selected out-of-grid rectangles give
`#REF!`. Other out-of-grid bindings may require loss permission.

Lossy inline `FILTER` needs automatic calculation and two absolute vectors of
2–256 cells on one or two sheets. Both ranges must use the same orientation, length
and starting row or column. The optional fallback keeps its literal text, finite
signed decimal or Boolean (`TRUE()` or `FALSE()`) type. An empty text fallback
requires blanks to be disallowed and accepts formula-produced empty text.
Zero matches without fallback, mask errors, unequal edited lengths, overflow
beyond the result reserve or growth past one extra source cell reject nonblank entries. Named
`FILTER` expressions are unsupported.

Sorting leaves a direct one-cell dropdown live. Other sorted dropdowns keep authored
order with a warning. Unsupported rules are omitted with binding diagnostics. Rich
messages and macros need loss permission. UTF-16 limits are 32 for titles, 255 for
prompts and numeric operands, 224 for errors and 8,192 for formulas. Adjacent
bindings share rectangles, including full-grid blank rules. Missing or duplicate
IDs, invalid flags and late definitions fail.

### Filters

Representable database names become defined names. AutoFilter supports one
row-oriented rectangle with headers per sheet. Zero-based fields accept numeric
and text comparisons, begins/contains/ends and their negations, empty/nonempty
tests and text selections. Fields combine with AND. One field accepts two same-type
comparisons or OR text selections. Selection items override condition attributes.
Literal wildcards are escaped.

Cross-column OR, excess clauses, case-sensitive text, regex, ranking, advanced
or copy filtering, deduplication, extra ranges and headerless or column filtering
need loss permission. Unsupported predicates are omitted as a whole. Requested
buttons can survive. Sorting, connections and subtotals have separate diagnostics.
Fields accept text or float/percentage/currency caches. Mixed, temporal,
Boolean, error and merged domains require loss permission.

Row visibility is independent of editable criteria, which set `filterMode` when
active. Hidden rows outside the range and repeats crossing its boundary keep manual
flags with warnings. Collation and coercion depend on the editor. Structured tables
are outside the profile.

## Printing and views

### Print layout

Table, master and page layouts inherit within their declaring part. Absolute same-sheet unions
retain every print cell. Settings preserve common paper sizes, orientation, margins, order,
centering, grid, headings, end comments, first-page numbering and contiguous print titles. Missing
margins use zero. Calc's referenced page layouts use 2 cm per missing edge when the workbook has
no default page layout. Calc's exact saved decimal-inch dimensions for A2 through A6, ISO B4
and B5, JIS B5 and B6, and C3 through C6, C65 and DL envelopes map to native paper IDs.

| Layout | Supported behavior and limits |
| --- | --- |
| Page breaks | `fo:break-before` and `fo:break-after` inherit, repeat and reset with `auto`. Adjacent declarations share a full-axis break. Grid edges create no empty page. Fitting can suppress breaks. Style edits leave them fixed. Excel and the XSD allow 1,024 per axis. The SDK allows 1,022 row and 1,023 column breaks. Column-flow breaks require loss permission. |
| Pagination | Integer 10–400% scales, independent axis fitting and one-page fitting. Other page totals use 100%. First-page and fitting counts reach 32,767. Rounded or clamped scales, side-specific layouts, automatic master sequences, separate display or graphics policies and custom dimensions require loss permission. Excel ignores custom dimensions and validators disagree. |
| Header and footer | Alignment, rich multiline text, first/even variants, explicit empties and ordinary fallback. Calc's empty disabled variants share the ordinary stories when neither role needs a separate variant. Fixed height includes the gap and reserves body margins even for enabled blank stories. Scaling adjusts the reserve. Fit-to-page with fixed height requires loss permission. Excel can show lines that Calc clips. The encoded limit is 255 UTF-16 units. |
| Header and footer fields | Page number/count, sheet name, file name/path and unformatted current date/time stay live. Calc's current print date with its generated plain two-decimal number style and cached date stays live. A Calc live title with its generated cache uses the current metadata title as diagnosed literal text for printable ASCII that fits. Fixed, adjusted, unrecognized, or other formatted or explicitly valued fields keep diagnosed caches. |
| Header and footer length | Each encoded variant fits 255 UTF-16 code units. Lossy conversion keeps the fitting prefix with a warning and cuts between complete commands and Unicode scalars. |

Header and footer loss permission covers Latin fallback for script-specific fonts in live names
and dates, fractional sizes, automatic color, images, tables, dynamic sizing or spacing, borders
and backgrounds. With loss permission, a Calc automatic story reserves the larger of its
minimum height and body gap. An ordinary single-line Calc story with an explicit zero minimum
and no gap reserves its largest font size as one initial line at 100% scale without fit-to-page.
Edits can change native text layout. Empty background-image resets are accepted.

Native defaults accept empty `PrinterName` and `PrinterSetup`, enabled `AllowPrintJobCancel` and
disabled `PrinterPaperFromSetup`. Other values need loss permission.

### Saved views

Explicit views retain selections, scrolling, freezes relative to the visible origin, zoom, preview
and grid, header, zero, outline and tab flags. Movable panes keep explicit positive twip positions
on every moving axis, with independent origins and the active pane. Page-break preview also needs
a worksheet-local zoom. Legacy pixel distances, mixed frozen/movable panes and other preview
splits preserve active-pane scrolling with loss permission. Zoom defaults to 100%, or 60% in
preview, and clamps to 10–400% with a warning. Fixed default row heights cover written rows and empty ranges. Dynamic
fitting and conflicts between view and print-zero flags require loss permission.

Hidden sheets keep cells and references. A hidden active sheet yields to the next visible tab or
the nearest preceding one. Without a saved choice, the first visible sheet opens. Loss permission
unhides the first sheet in an all-hidden workbook.

| Setting | Mapping and limits |
| --- | --- |
| Tab colors | Inherit from table styles. Explicit RGB includes black. The older OpenOffice spelling works. Conflicts keep the standard color with loss permission. |
| `ShowPageBreaks` | Guides are per sheet and independent of views, preview, manual breaks and scaling. Excel can initialize guides during pagination queries. Calc drops the hide flag on resave. View-scoped flags need loss permission. |
| `GridColor` | 24-bit RGB or automatic `-1`, including view resets. The shared palette allows 64 grid colors. Visibility, cell RGB and automatic foregrounds are independent. Other alpha colors need loss permission. |

Configuration flags use unique typed Booleans. Diagnostics name unmapped keys or registries.

`VisibleAreaLeft/Top/Width/Height` set the embedded window on the first view's sheet. Twip-rounded
widths and cached heights account for repeated blanks and hidden dimensions. RTL mirrors horizontal
coordinates from the sheet origin. Missing or zero dimensions use defaults. Partial cells snap with
a warning. Unknown or out-of-space geometry needs loss permission. Out-of-bounds rectangles fail.

### Workbook settings

Calc's explicit Excel A1 string-reference setting and scalar worksheet `INDIRECT` formulas
stay active. With loss permission, Calc also retains its combined Calc and Excel A1 mode
and the explicit Excel R1C1 setting. Combined A1 accepts both sheet separators. Other
editors can reject dot-separated sheet references in text. In Excel R1C1 mode, existing
scalar `INDIRECT` and generated reference formulas use explicit R1C1 arguments.
Other explicit string-reference modes require loss permission.

- `ScriptConfiguration` keeps workbook (`*doc*`) and sheet `CodeName` independently of display names.
  Empty or unassigned names stay absent. Identifiers allow 31 UTF-16 units. Incompatible names and
  case-insensitive collisions warn and are omitted. Missing sheet bindings, duplicates and malformed
  scalars fail. Macro projects are unsupported.
- `LinkUpdateMode` keeps never-update (0), automatic (2) or application-selected (3). Forced prompt
  (1) falls back to the application setting with loss permission. Conversion leaves links unopened.
  Pinned Calc reports application-selected mode on import.
- Nonpositive `ImagePreferredDPI` integers disable resolution. Positive values need loss permission.
  Native save defaults disable `EmbedFonts`, `IsDocumentShared` and `EmbedOnlyUsedFonts` and enable
  all three script selectors. Opposite values and embedded font assets need loss permission.
- `LoadReadonly` is independent of the modify verifier, sheet protection and calculation. Nonzero
  legacy 16-bit `ModifyPasswordHash` keeps the verifier under reservation name `Unknown`. Zero omits
  it. Other forms keep the recommendation with loss permission. Cells remain unencrypted.

[Editor save settings](properties.md#editor-save-settings) and [package previews](properties.md#package-thumbnails).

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
