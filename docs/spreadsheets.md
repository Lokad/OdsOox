# Spreadsheet conversion: ODS → XLSX

See the [usage example](../README.md#use-the-library) and
[stream and memory contract](memory.md) for `SpreadsheetConverter.ConvertAsync`.

## Packages and values

ODS input uses ODF 1.2–1.4 in single-disk ZIP32 with UTF-8 part names and stored or deflate
compression. The first entry is the stored mimetype, with no local extra field and a matching
manifest entry. The reader checks identities, paths, headers, manifest references and CRCs of
consumed parts. Encryption, ZIP64, DTDs and external XML entities are unsupported. Empty script
and event registries are accepted. Other registry content needs loss permission and is omitted.

The reader accepts omitted column declarations. `tests/fixtures/SOURCE-SCHEMA.md` in the source
checkout records schema and compatibility checks. Output uses Transitional SpreadsheetML/OPC,
inline strings and fixed timestamps and ordering. ZIP32 output allows 65,534 parts, with sizes
and offsets below the ZIP64 sentinel. Unrepresentable or case-insensitively duplicate sheet names fail.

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

ODF 1.4 errors use `office:value-type="error"` and a nonempty `office:string-value`.
Constants and caches accept `#DIV/0!`, `#NAME?`, `#N/A`, `#NULL!`, `#NUM!`, `#REF!` and
`#VALUE!`. Ordinary strings with those tokens stay text. The prose-only `office:error` attribute,
unknown codes and display-only errors fail under both policies. Unsupported captions and rich
error formatting need loss permission.

Paragraph tabs, CR and LF in raw text become spaces. Spaces collapse across spans and trim at the
ends. Explicit `text:s`, tabs, breaks and NBSP survive. Without `office:string-value`, lossy mode can
retain space-only paragraphs in multiline literal strings or one trailing ASCII space in plain
single-paragraph strings, with a warning. Strict mode rejects the ambiguity. Scalar
`office:string-value` retains literal whitespace. Paragraph boundaries, hard breaks and scalar LF
enable wrapping. Lossy mode overrides conflicting no-wrap with a warning. Fixed row heights can clip.

### Calendar and number formats

#### Date systems

The 1900 system maps January 1 to 1, February 28 to 59 and March 1 to 61. February 29 has no mapping.
Before March, Excel can show the previous weekday and Calc the previous day. Calendar-formatted
numbers start on March 1. Earlier typed dates fail with numeric or elapsed formats, cell formulas
or used value-validation predicates. Prompt-only controls and unused rules are exempt.

Years 1900–9999, unzoned clocks and XML end-of-day `24:00:00` use 100 ns resolution. Rounding into
another day fails. Zoned and earlier dates, negative durations and calendar month or year durations
are unmapped. Fixed durations must be below 2,958,466 days.

A January 1, 1904 epoch uses the native 1904 system in a chart-free workbook if typed dates start
on January 2 and calendar-formatted numbers start at serial 1. Stored numbers keep their values.
Calendar algorithms, dependent matching formulas, the 1900 fallback for other 1904 workbooks or
epochs, displayed precision, partial-cell matching and iteration require loss permission.
See [saved results](#defined-names-and-saved-results) for calculation mode.

Date, time, percentage and currency cells retain source type, value and unit in the cell
`extLst/ext` with URI `urn:lokad:odsoox:source-scalar:1`. Its `scalar` element in
`urn:lokad:odsoox:source-data:1` contains the ODF `office:*` attributes with canonical calendar
or ISO-duration spelling. Native display and calculation use floating-point precision.

#### Number pictures

Explicit styles take precedence over typed fallbacks. Styles resolve in their declaring part
with common named fallback, inheritance and defaults. The fallbacks use ISO dates and clocks,
elapsed hours with milliseconds, and two decimal places for percentages and amounts with literal
currency codes. Omitted decimal precision uses native General and can display differently.

- Native fields include padding, grouping, optional decimals, scientific notation, quoted literals,
  Gregorian fields and localized names, clocks, elapsed fields, AM/PM, percentage scaling and text
  placeholders. A spacing `number:fill-character` of one UTF-16 code unit can fill a worksheet picture
  with an explicit field. Chart, extra and General fills require loss permission.
- Decimal scaling supports powers of 1,000 up to a divisor exponent of 128 plus decimal slots,
  plus two for percentages. Engineering intervals 2–30 keep mantissa padding, including zero.
  Other factors, grouped padding wider than the interval and overlength zero sections require loss permission.
- Explicit ungrouped decimals accept `number:embedded-text` at positions 1–30 from the right, or
  before the first digit in shorter numbers. A single space aligns optional digits. Other active
  replacements require loss permission, including an empty replacement with only optional digits
  because Excel shows a decimal point on whole values.
- Fixed-precision en-US and en-GB decimal and percentage pictures, plus en-US USD, keep
  parenthesized negatives with optional red and a matching `value()>=0` branch. Decimal and
  percentage pairs with matching locale tags and volatile sign branches support an explicit zero
  picture with literal text and an optional fixed-precision field. A percent zero field requires
  percentage sign sections. US decimal sign branches accept a literal dollar prefix.
  Named en-US and en-GB currency pairs can reserve the closing-parenthesis width in
  the nonnegative section when both branches use the same two-decimal mask and
  red parenthesized negatives.
  Named currency pairs with red parenthesized negatives require the same explicit
  symbol in both branches. en-GB supports ungrouped whole pounds and grouped or
  ungrouped two-decimal pounds with a leading pound sign. en-CA and es-MX support grouped
  or ungrouped two-decimal amounts with a local dollar or peso sign first. Named en-CA
  worksheet formats support matching grouped or ungrouped whole dollars or cents, red
  parenthesized negatives and either numeric zero or a dollar sign followed by an en dash at exact zero.
  Cent formats can reserve the closing-parenthesis width in the positive and exact-zero sections.
  en-IE supports
  grouped or ungrouped two-decimal euros with a leading euro sign. de-CH keeps
  two-decimal francs with a leading `CHF` and one ordinary space. Grouped francs require
  loss permission because Excel uses its configured grouping separator. With loss permission,
  de-DE keeps grouped or ungrouped two-decimal euros with an ordinary space before
  the trailing euro sign. Named de-AT worksheets keep the same spacing and support
  red parenthesized negatives and exact zero as a numeric amount or an en dash before
  the euro sign. Excel and Calc can use their configured decimal and grouping separators.
  With loss permission, pt-BR keeps grouped or ungrouped
  two-decimal reais with a leading `R$` and the same ordinary or no-break space in both branches.
  With loss permission, sv-SE keeps grouped or ungrouped two-decimal kronor with
  a trailing `kr` and an en dash at exact zero.
  ja-JP supports grouped or ungrouped whole yen with a
  leading fullwidth yen sign (U+FFE5) and Western
  digits. fr-FR supports ungrouped whole euros with an ordinary space before the trailing
  euro sign. Both locales can display an en dash at exact zero. These currency formats
  require loss permission in differential formats. ko-KR supports named whole-won sections
  with a leading fullwidth won sign (U+FFE6), red parenthesized negatives and an en dash at exact zero.
  The sign can be tight, separated by an ordinary space for ungrouped amounts, or separated by a no-break
  space for grouped amounts. Tight ungrouped sections can show numeric zero instead. Excel uses its
  configured grouping separator. The same sections can preserve the narrow won sign (U+20A9). When Calc uses that
  glyph as the cell’s currency identifier, the matching narrow ko-KR format retains the glyph and records `KRW`
  in the source-value extension. Differential formats require loss permission.
- With loss permission, named de-DE, es-ES, fr-FR, it-IT and nl-NL fixed-precision decimal and
  percentage pairs keep a matching nonnegative picture and red parenthesized negatives.
  French ungrouped two-decimal percentages can show an en dash at exact zero and keep
  one ordinary space before `%` in both sign sections.
  Grouped pictures with one required whole digit allow optional fractional digits after at least
  one required fractional digit. A decimal pair can share a suffix of a space and ASCII letters,
  with an optional degree sign before the letters. German two-decimal pairs also keep
  grouped ` m²` and ungrouped ` m³` suffixes.
- Qualified en-US and en-GB decimal and percentage sections keep black, blue, cyan, green,
  magenta, red, white or yellow independently of the cell font. The palette and percentage zero
  pictures require loss permission in differential formats. A fourth section accepts one text
  placeholder with literal affixes. Calc can omit affixes on formula text and typed numeric-looking
  strings where Excel applies them.

Other conditional or colored styles, unmapped locales, automatic ordering and implicit currency
symbols require loss permission. Limits are 30 digit or decimal positions, seven fractional
second digits, 255 characters per code and 200 distinct custom codes per workbook.
[Excel number formats](https://support.microsoft.com/en-us/excel/get-started/available-number-formats-in-excel).

#### Locales, calendars and numerals

`number:rfc-language-tag` overrides split two-letter language and country codes and supports a
four-letter script. A lone `en` or `US` selects en-US. Fixed IDs include numeric regions such as
en-029. Unscripted Azerbaijani uses Latin. Explicit chart tags require a fixed ID. The worksheet
fallbacks are fr-DZ → fr-FR, sw-TZ → sw-KE, gsw-CH → de-CH, en-KE → en-GB and ca-AD → ca-ES.
[Microsoft locale IDs](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-lcid/a9eac961-e77d-41a6-90a5-ce1a8b0cdb9c).

| Profile | Supported fields and editor limits |
| --- | --- |
| ja-JP | Explicit `gengou` supports short and long era names, padded era years and mixed Gregorian years. Short fullwidth digits cover HH:MM:SS with optional milliseconds and Gregorian YYYY-MM-DD, YYYY年MM月DD日 and YYYY年M月D日. They also cover a long era name with year/MM/DD or year年MM月DD日 when all date fields use `gengou`. |
| zh-TW | Explicit `ROC` supports Minguo years, era names and mixed Gregorian years. Minguo year or era fields before 1912 require loss permission. Short fullwidth digits cover YYYY-MM-DD with all fields explicitly Gregorian, HH:MM:SS with optional milliseconds, and AM/PM HH:MM:SS with optional milliseconds. Fullwidth elapsed time requires loss permission. Excel configured for en-US displayed Gregorian years in the tested ROC era-year picture. |
| Thai | Gregorian or Buddhist fields with Western or Thai digits. Mixed years require diagnosed Gregorian fallback. Qualified leading Buddhist era names use literal captions alongside editable dates and clocks. Short Thai transliteration covers worksheet HH:MM:SS clocks with optional milliseconds and an optional AM/PM marker before or after the padded clock, elapsed [HH]:MM:SS and [MM]:SS with optional milliseconds, elapsed [SS].000, decimals, percentages, mixed `# ??/??` fractions and amounts with an explicit baht prefix. Calc can drop the separate Thai locale tag after a baht format changes to Western digits. |
| fa-IR | Persian dates require `persian` on all calendar fields. Mixed calendars require loss permission. Short Persian transliteration applies to dates and numbers. Calc shows Gregorian dates and Western digits in scientific notation. |
| Arabic and Hebrew | Gregorian dates. Saudi Arabic Hijri weekday fields with Western digits keep their names alone or beside Gregorian date fields. Short Arabic-Indic transliteration applies to Arabic Gregorian dates and numbers. |
| hi-IN, mr-IN, ne-NP, bn-IN, bn-BD | Short Devanagari or Bengali digits for two-decimal numbers and percentages, HH:MM:SS clocks with optional milliseconds, and YYYY-MM-DD with all fields explicitly Gregorian. |
| hi-IN, mr-IN, bn-IN, bn-BD | Ungrouped two-decimal ₹ in the Indian locales and ৳ in bn-BD keep an immediate prefix, a prefix with one space, or a suffix with one space. |
| bn-BD | Grouped taka cents use three-digit groups and keep an immediate ৳ prefix or a one-space suffix. Matching two-decimal sign sections retain red parenthesized negatives and an en dash at exact zero for grouped prefix, grouped suffix and ungrouped prefix pictures. The grouped prefix can also display numeric zero. |
| hi-IN, bn-IN | Matching ungrouped whole-rupee or two-decimal sections retain red parenthesized negatives and an en dash at exact zero for an immediate ₹ prefix or a one-space suffix. The prefix can also display numeric zero. |
| gu-IN | Short Gujarati transliteration in HH:MM:SS.000 clocks and YYYY-MM-DD with all fields explicitly Gregorian. |
| my-MM | Date, currency and number pictures support short Burmese transliteration. Explicit digits also cover padded worksheet HH:MM and elapsed [HH]:MM, with optional seconds and milliseconds. Padded wrapped clocks support trailing Burmese AM/PM. Omitted transliteration uses Western digits. Calc can change digits or currency or fraction display on import. |

Other calendars and numeral systems require diagnosed fallback. Excel uses its configured separators
and can save a locale placeholder in place of a fallback. Calc can drop named tags on save or use
its profile locale on import for sw-KE, az-Cyrl-AZ, bs-Cyrl-BA, es-419, es-CU, es-US, fr-029, fr-CD,
fr-CM, fr-HT, fr-MA, fr-RE, hr-BA, ru-MD and both Serbian scripts in BA. Localized names and AM/PM
also vary by editor and region.

#### Fractions

Fixed denominators range from 1 to 32,768. Variable pictures accept explicit all-nine maxima of
1–30 digits. Numerator and denominator alignment, whole-part padding and grouping are independent.
Omitting `min-integer-digits` selects an improper fraction. Zero keeps an optional whole part.
Sign pairs share picture and locale unless specified.

| Locale or profile | Editable pictures and limits |
| --- | --- |
| en-US, en-GB, fr-FR | `# ??/??`, `??/??`, `# ???/???`, `???/???`, `# ?/8`, `# ?/16`, `# ??/32`. British and French `# ??/??` pairs can share ` ft`. |
| de-DE, es-ES, it-IT, nl-NL | Ungrouped mixed `# ??/??` and `# ?/16`, plus `# ???/???` in es-ES. |
| en-US, en-GB grouped | `#,##0 ??/??` and `#,##0 ???/???` with optional matching ` ft`, plus fixed `#,##0 ?/8` and `#,##0 ???/100`. |
| en-US worksheet | `# ??/??` capped at 99 supports blue negative parentheses. Matching named pictures support `value()>=1` with red parentheses below 1. The threshold requires loss permission in differential formats. |
| ar-SA worksheets with loss permission | Named matching Arabic-Indic `# ??/??` sections keep red parenthesized negatives. Excel can show Western zero or round small nonzero fractions differently. |
| en-US, nl-NL worksheets | Cap 99 for nonnegative values and 999 for red negatives. Loss permission in differential formats. |
| Fully zero-filled numerators | Two or three digits in mixed and improper en-US, en-GB and fr-FR, or grouped en-US and en-GB. Matching ` ft` in two-digit grouped English or ungrouped mixed British and French pictures. |
| Worksheet pairs with loss permission | Red parentheses in it-IT improper `??/??` and de-DE grouped `#,##0 ??/??` capped at 99. Named en-US pairs use fixed sixteenths for nonnegative values and red thirty-seconds for negatives. |
| Named grouped variable worksheet pairs with loss permission | Caps 99 and 999 with red negatives. In de-DE and fr-FR, optional or zero-filled numerators can share ` ft` or ` m`. In en-GB the shared suffix is ` m`, plus ` ft` with three zero-filled digits. In es-ES, it-IT and nl-NL, optional numerators can share ` m`. |
| Named grouped fixed worksheet pairs with loss permission | In de-DE, en-GB, es-ES, fr-FR, it-IT and nl-NL, `#,##0 ?/16`, `#,##0 ??/32` and `#,##0 ??/64` keep red negatives and optional matching ` ft` or ` m`. The same profile covers `#,##0 ?/8` in all but en-GB. `#,##0 ?/4` also keeps matching sections in de-DE without a suffix and in en-GB with an optional ` ft` suffix. |

Ungrouped en-US worksheets keep two blank whole slots in standalone pictures and matching sign
pairs, with two optional numerator slots for fixed sixteenths. Red negatives in `?? ??/??` and
`?? ???/???` require loss permission for near-zero rounding, as do blank-whole differential pairs.
A Calc maximum numerator width equal to its explicit minimum is redundant for fixed fractions.

Extended zero-filled numerators need explicit minima and worksheet caps of 99 or 999.
Wider maxima retain leading optional slots up to 30 total. The en-US worksheet picture
`# ??/00` capped at 99 requires loss permission. Other extended zero-filled denominators,
grouped sign pictures and suffixes also require loss permission.

| Lossy fallback | Result |
| --- | --- |
| Explicit maximum through eight digits | Widen as needed to the same-width all-nine bound. One warning covers widening, clipping excess denominator padding or both. |
| Omitted maximum with explicit numerator minimum 0–30 and denominator minimum 0–8 | Choose a finite maximum from 9 to 99,999,999 and report it. A zero denominator minimum keeps one optional slot. |
| Other unsupported maxima or padding | Use General, or omit excess padding for a fixed denominator. |

Stored values, caches and units survive display rounding. Midpoints can differ in either en-US
fixed sign branch and in grouped fixed profiles. Grouped fixed pictures can also pad blank fractions
differently. Capped it-IT improper and de-DE or fr-FR
grouped optional pictures may show zero for small nonzero values. Grouped es-ES, it-IT and nl-NL
variable pairs can also differ at small nonzero values. Excel normalizes typed negative
zero and can show one fewer zero in a rounded-zero mixed numerator. For `# ??/00`, Excel hides
that fraction and Calc shows `0/01`. At one denominator digit, mixed `±0.0625` is hidden in Excel,
which shows improper `0/1`, while Calc shows `±1/9`.

Excel can suppress `±1/99999999` and approximate other values differently. With enough column
space it retains all-nine widths 8–30 with zero or full denominator padding. Calc displays
General at widths 9–18 in ODS and XLSX. At 19–30 it displays a one-digit fraction in ODS
and General in XLSX. Other editors can ignore large maxima or source style scope.

## Styles and geometry

Styles resolve within their declaring part and family. Cell style, parents, row, column and family
defaults apply in that order. Omission continues lookup. `normal` and `none` reset properties.
Cycles and missing references fail. Flattening keeps gallery names and nondefault styled blanks.

Styling retains roman, swiss, modern, script and decorative font hints. Direct hints need a face on
the same element. Matching names share hints within scope, and a face change clears its classification.
Loss permission covers conflicting hints (the alias wins), system-family selection, active pitch,
unbound faces, secondary family names, quoted internal commas, conditional family changes and
header/footer hints. Explicit or inherited names survive. A named Calc reset can use the workbook
default. Unused faces can omit a family. An empty content-local declaration can omit the pitch warning
when its aliases go unused and drawing scope is known.

| Property group | Supported values and bounds |
| --- | --- |
| Fonts and rich spans | Latin, East Asian and complex profiles with family or alias, 1–409 pt absolute size, bold and italic. Underline, strike and RGB or automatic color are shared. Family names allow 31 UTF-16 units. |
| Cell formatting | Solid RGB or transparent fill, outer and diagonal borders, left/center/right/justify, top/middle/bottom, wrapping, shrinking and rotations of 0–90° or 270–359°. |
| Borders | Solid, dotted, dashed and double. Native thin, medium and thick widths. Zero removes the line. |
| Style tables | Named styles allow 255 UTF-16 units. A workbook can have up to 65,490 cell formats. |
| Lengths | pt, pc, in, cm and mm. Row heights reach 409 pt. Column widths reach 255 units of the default font. |

Border shorthands need width, style and RGB. Solid outer borders in [0.255, 0.275) mm map to thin.
Other profiles allow 0.01 pt around 0.75, 1.5 and 2.25 pt. Wider quantization, independent double-line
widths, padding, language and other unmapped properties need loss permission. `style:diagonal-bl-tr`
and `style:diagonal-tl-br` inherit and reset independently. Conflicting diagonals keep the top-left
to bottom-right line with loss permission.

`style:text-align-source="fix"` uses paragraph alignment or left. `value-type` aligns strings left
and other fixed scalars right, including Booleans and errors. The selector and paragraph alignment
inherit independently. Omission uses paragraph or native General alignment. Type-dependent formula
alignment uses General with loss permission. Conditional selectors and rich numeric or Boolean
displays also require it. Typed caches survive, and dormant alignment is lost on edits.

Nested spans inherit and reset against the cell font. Underline type and style inherit independently.
Width `auto` and color `font-color` use native size and text color. Separate cell underline colors
and thicknesses need loss permission.

Script profiles inherit independently, with Latin as the default. Literal cells, notes and print text
use ODF script classes and scoped aliases. Weak characters follow the preceding script. Tabs, breaks
and unknown recalculated types or values use Latin. Existing runs retain their font and edits can
lose dormant script choices. With loss permission, font names survive while font sources and embedded
fonts stay unopened and are omitted. Fixed literal pictures can use one font. Formula results and
pictures needing multiple script fonts, relative sizes or script overrides require loss permission.

`style:use-window-font-color` selects automatic color independently of RGB. Full opacity and Calc's
zero marker with explicit automatic color produce opaque text. Other opacity values need loss
permission. RGB inherits while automatic color is active. Explicit false restores inherited RGB or
black. Flattened cell, run, note and conditional styles lose dormant RGB on edits. System settings
govern automatic color. Dark-background printing remains unqualified.

Rows use saved heights, including optimal heights. An explicit default without a cache uses
15 pt. Fixed repeats keep separate row records. Explicit styled blanks keep their own style
through row and column default edits.

Fixed columns use 1/256-character units and 96-DPI maximum digit widths for regular Arial 10/12,
Aptos 11, Calibri 11, Times New Roman 11 and Verdana 10. Other fonts use Arial 10 metrics
with a warning. Visible styled columns with implicit widths use the 96-DPI native estimate.
Named styles keep declared widths. Excel applies the sheet default to inherited columns even
after unhiding. Calc can use its application default. DPI and font substitution affect display.
Automatic and relative column sizing require loss permission and fall back to Arial 10, General.

Table `style:writing-mode` keeps horizontal layout (`lr-tb`/`lr`, `rl-tb`/`rl`) across defaults,
parents and resets. `page` selects page direction. Omission keeps the table default. All saved
views receive the resolved direction. Cell addresses, formulas, values, merges and text reading
order stay independent. Vertical and sideways modes require loss permission.

### Protection

Protection controls editing in unencrypted XLSX. Cell styles retain edit locks and formula
visibility across inheritance, resets, row and column defaults, blanks and supported conditional
styles. The fixed style applies when no condition matches. Formula results stay visible.

`loext:table-protection` preserves selection for locked and unlocked cells and permissions for
row and column insertion/deletion, filters and pivots. It accepts `true`/`false` with XML whitespace,
historical `table`/`officeooo` elements and selection aliases. It denies omitted options. Without
the element, protected sheets allow selection. Options are dormant on unprotected sheets. Pivot
permissions are independent of pivot table support.

Two-byte base64 keys with `table:protection-key-digest-algorithm` set to
`http://docs.oasis-open.org/office/ns/table/legacy-hash-excel` copy to the XLSX legacy verifier
without password recovery. Zero and verifiers on unprotected sheets also survive. Other
algorithms, including default SHA-1, second digests and incompatible keys require a warning and
loss permission to drop the password requirement.

Cell `table:protected="false"` keeps style protection. `true` needs loss permission to omit the
independent lock. Malformed flags fail. Whole-cell hiding needs loss permission and keeps the
cell locked, the formula hidden and the displayed content visible. A hidden number format would
keep the content hidden after unprotection.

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
absolute references, sheets, whole axes, unions and intersections. Repeated cells keep
authored addresses. Numeric literals use exact binary64 arithmetic where Excel would
change the value. Editors recalculate formulas. Excel can flush subnormals to zero.
[Excel floating-point limits](https://learn.microsoft.com/en-us/troubleshoot/microsoft-365-apps/excel/floating-point-arithmetic-inaccurate-result).

XLSX limits formulas to 8,192 characters, 64 nested functions and 255 arguments
per function, including generated syntax. Invalid grammar or bounds fail under
either loss policy. Dynamic spills and label references require loss permission.

Authored arrays with both dimensions keep their fixed rectangle, including a single
cell. Supported expressions and typed constant arrays keep evaluation context, type,
position and saved values. The rectangle can crop results, repeat a singleton axis
or show `#N/A` beyond them. Overlapping repeated anchors, formulas or merges fail
under either policy. Calc can display logical array results as numbers with numeric `TYPE`.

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
  `MONTHS`, `WEEKS`, `WEEKSINYEAR` and `YEARS`. `EASTERSUNDAY` accepts this prefix or the bare
  spelling saved by Calc.

With the default calendar, scalar comparisons accept cells, literals, arithmetic, concatenation
and `INDEX` over one worksheet reference. `IF`, `CHOOSE`, `IFERROR` and `IFNA` can
select those operands or blanks. Logicals compare as 0/1. Numeric comparisons use
Calc's near-equality tolerance and distinguish representable integers. Text equality
defaults to case sensitive. An explicit false flag ignores case. An explicit true flag
needs loss permission for ordered text or equality outside this profile. Ordering depends
on locale. If both operands select error cells, the right error wins. Other errors
follow evaluation order.

Single-cell arrays can share comparisons across logical expressions and homogeneous `IF`
branches. Mixed-type `IF` conditions can share one repeated pair. Long logical expressions
can share `INDEX` positions across lazy branches and supported error handlers. Scalar logical
and rounding functions can share scopes for conditional text. Composed `AND` and `OR` keep
eager errors and native range handling.

| Branch | Behavior |
| --- | --- |
| `IF` | Condition only returns a logical. Omitted third argument returns `FALSE`. An explicit empty branch gives numeric zero. Calc keeps the outer conditional and mixed result types when a cell is compared with a numeric literal of magnitude at least `1E-280` and one arm uses a generated scope. |
| `CHOOSE`, `IFNA` | Native `CHOOSE` keeps Boolean and text results. `IFNA` takes two scalars and uses its fallback for `#N/A`. |
| `COM.MICROSOFT.IFS` | Up to 127 ordered scalar pairs, with omitted conditions false. With literal or supported error results, text coercion covers one direct-cell condition or one or two followed by a `TRUE()` fallback. Empty or unrecognized text gives `#VALUE!`. Two supported equalities between cells and numbers followed by `TRUE()` share bindings for numeric, Boolean and text literals and supported errors. The second equality runs after the first returns false. |
| `COM.MICROSOFT.SWITCH` | Up to 126 ordered scalar pairs and a default. A standalone worksheet call with a direct-cell selector and numeric literal keys can use locale-dependent key spellings. Blanks fall through, logicals match 0/1, and numbers and errors retain their behavior. Verified in Calc en-US and cs-CZ and Excel with a decimal point. |

`IFS` and `SWITCH` use editor coercion outside the rules above. Unmapped omissions and
explicit unreduced ranges need loss permission. Composed scalar `SWITCH` formulas apply the spelling rule once, preferring a
direct call, a direct result arm of an unchanged three-argument scalar `IF`, then a
complete scalar `POWER` operand. Rewritten or ambiguous sites and keys outside XLSX
limits use native coercion.

With the default calendar, direct worksheet `INDEX`, `ABS` and scalar arithmetic
keep live selectors over one worksheet reference. Scalar uses intersect at the caller.
A complete `INDEX` argument to `SUM` reads the whole range, counts logicals, ignores
text and retains column-order errors. An omitted position is zero and leaves its axis
unrestricted. Arithmetic on cells and literals (`+`, `-`, `*`, `/`, `%`) coerces numeric,
logical, ISO date and clock text. Positions truncate within signed bounds. Worksheet
comparisons keep Calc's approximate rounding of numbers and decimal text. Elsewhere
Excel can choose a different position for decimal text near an integer.

Worksheet, defined and authored-array `OFFSET` keep live references. Anchors include
names, nested `OFFSET`, explicit same-sheet ranges or intersections, and reference-form
`INDEX`, `IF` and `CHOOSE`. Reference-form `INDEX` accepts same-sheet lists and two-argument
row-vector selection. `IF` and `CHOOSE` need scalar selectors and contiguous branches.
`IF` also allows `#N/A` branches. Scalar and disjoint anchors need loss permission. Positions use
Calc's near-integer rounding. Scalar geometry defaults empty offsets to zero and omitted
or empty dimensions to the anchor size. Explicit dimensions must round positive. Direct
reference and literal coercion errors follow Calc's reverse argument order.

Live Boolean `OFFSET` array results become 1/0. For a selected physical blank, Calc can
keep empty-cell behavior and Excel recalculates to zero. Authored-array `SUM` and
`SUMPRODUCT` count Boolean cells reached through `OFFSET` and ignore text. Arrays and
`SUMPRODUCT` return `#VALUE!` for invalid geometry and retain errors in valid cells.
Unqualified array consumers and formulas needing multiple generated scopes need loss permission. See
[validation](#validation) for list sources and [saved results](#defined-names-and-saved-results)
for Calc-specific cache errors.

### Finance

#### Scalar cash flow and depreciation

With default calendar settings, scalar finance functions accept `INDEX` over
one worksheet range and intersect row, column and area results at the caller.
Multi-area selections need loss permission.

| Functions | Inputs, defaults and error behavior |
| --- | --- |
| `FV`, `PV`, `PMT` | Scalar rate, periods, amounts and timing. Balance and timing default to zero. Nonzero timing pays at period start. `PMT` needs positive periods. Undefined powers and out-of-range results give `#NUM!`. Direct multi-cell areas and reference operators need loss permission. |
| `IPMT`, `PPMT` | Same cash flow and timing, with payment periods from 1 through the final payment, including fractions. Other periods give `#VALUE!`. |
| `ISPMT` | Equal-principal interest with signed or fractional periods. Period zero uses full principal. Zero total periods give `#NUM!`. |
| `SLN`, `SYD` | Signed and fractional lives and periods. `SLN` gives `#DIV/0!` at zero life. `SYD` gives `#NUM!` at 0 and −1. |
| `DB`, `DDB` | `DB` rounds the rate to three decimals, caps life at 1,200 and defaults to 12 months in year one. `DDB` defaults to factor 2, allows fractional periods within life and respects salvage. Empty options give `#VALUE!`. |
| `VDB` | Fractional lives and interval boundaries, including negative salvage. Defaults to factor 2 and enabled straight-line switching. |
| `CUMIPMT`, `CUMPRINC` | Inclusive payment bounds use Calc's approximate floor. Rate and present value must be positive. Timing is 0 or 1. Blank cells supply zero and empty arguments give `#VALUE!`. |
| `EFFECT`, `NOMINAL` | At least one period before approximate flooring. Zero rate qualifies for `EFFECT` and gives `#VALUE!` in `NOMINAL`, which needs a positive rate. |
| `RRI`, `PDURATION` | `RRI` requires positive periods and a nonzero starting value. Zero ending value yields −100%. Opposite-sign balances need a whole reciprocal period count. `PDURATION` requires positive inputs and can return negative durations. |
| `NPER` | `PMT` cash flow and timing. Equal and opposite balances give zero periods. Undefined real growth ratios give `#NUM!`. |
| `RATE` | Same cash flow and timing. The guess selects the root. Omission starts at 10% with retries. Empty arguments and blank cells start at zero. Nonpositive periods give `#VALUE!`. Undefined rates or non-convergence give `#NUM!`. General `LET` composition needs loss permission. |

A whole-cell Calc `FV` can take `IRR` with a local vertical range and live local
guess, or six-operand `RATE`, as its entire rate. `RATE` and the remaining `FV`
operands accept local cells or numeric literals. Optional `FV` operands can be omitted.

`SLN` and `SYD` intersect rows, columns, whole axes and foreign-sheet rectangles
at the caller's coordinates. A miss gives `#VALUE!` before coercion. `SUMPRODUCT`
and paired statistics take rectangles and live `INDEX` slices, including under
`IFERROR` and `ISERROR`, with matching reduced shapes. Depreciation broadcasts
singleton axes and gives `#VALUE!` beyond shorter non-singleton operands.
Arithmetic (`+`, `-`, `*`, `/`, `%`) crops unequal non-singleton axes and also
takes cells and numeric or error literals. Other array consumers need loss
permission. Excel can reject numeric text such as `1E308`.

#### Schedules and returns

| Function | Inputs and evaluation |
| --- | --- |
| `FVSCHEDULE` | Scalar rates, constant arrays, areas, intersections and `INDEX`. Ranges and arrays skip text, coerce logicals and give `#VALUE!` for errors. Scalars coerce numerically and propagate errors. Bare names, unreduced computed areas and unions need loss permission. |
| `IRR` | Skips blanks and text. Areas, named sequences and `INDEX` allow up to 1,048,576 cells. A one-cell name gives `#VALUE!`. The guess selects the root in up to 20 Newton steps. Non-convergence gives `#NUM!`. Mapping saved `Err:523` to `#NUM!` needs loss permission. |
| `MIRR` | Accepts arithmetic on literal arrays and counts zero and logicals as periods. Errors propagate. A missing sign gives `#VALUE!`. Undefined discounts or fractional powers of negative ratios give `#NUM!`. Conditional or computed worksheet areas need loss permission. |
| `NPV` | Discounts from period one. Areas read by row and skip blanks and text. Constant arrays read by column and require numbers or logicals, each taking one period, including zero and false. Missing scalars count as zero and scalar text gives `#VALUE!`. Named areas and `INDEX` over explicit areas allow 1,048,576 cells. Larger explicit areas and computed-area intersections need loss permission. |
| `XNPV` | Needs equal schedule lengths and at least two pairs. Text and blanks count as zero and logicals as 0/1. Rate errors propagate. Invalid schedules or discounts give `#VALUE!`. |
| `XIRR` | Needs both payment signs. Omitted or empty-text guesses use 10%, and blank cells use zero. Invalid schedules and non-convergence give `#VALUE!`. Nested calls need loss permission. |

`IRR` and `MIRR` read by column. `XNPV` and `XIRR` pair by row and use truncated
dates, the first date and a 365-day year. Multi-sheet areas and unions need loss
permission in `IRR`, `NPV`, `XNPV` and `XIRR`.

Recalculation uses `LET`, `SEQUENCE` and `FILTER` for `IRR` and `NPV`, also
`HSTACK` for `NPV`, and `LET` and `SEQUENCE` for `XNPV`. Excel uses `REDUCE`
and `LAMBDA` for `RATE` and the `XIRR` retry grid. Pinned Calc uses native iteration.

### Scalar and text functions

A complete worksheet `LET` supports one or two local bindings to `N(cell)`,
numeric literals or arithmetic over earlier bindings. At least one `N` must
read a direct cell. The body accepts numbers, locals and arithmetic over them.
Other bindings, nested `LET` and array contexts require loss permission.

#### Text conversion

These parsers use Microsoft 365 regex functions in Excel.

| Function | Live inputs and limits |
| --- | --- |
| `VALUE` | Qualified en-US numbers, currency, percentages, dates and clocks with the default worksheet epoch. Dates use the two-digit year window. Arrays also use `MAP`. Excel returns `#NUM!` for nonzero subnormals. Editable text in names or validation, unions and multi-sheet references require loss permission. |
| `NUMBERVALUE` | Editable text and separators, with Calc rules for omitted separators, grouping before the decimal point, XML whitespace and trailing percentages. Excel also uses text functions and can round subnormals to zero, return `#VALUE!` or round large values to 15 significant digits. |
| `DATEVALUE`, `TIMEVALUE` | Scalar dates, clocks and date-times. `DATEVALUE` requires the default epoch and applies the two-digit year window to short numeric and month-name dates. `TIMEVALUE` requires default date settings. Local spellings can vary by editor. |

`FIXED` can group digits. `DOLLAR` uses local currency and an en-US leading
minus. Both use editor separators for editable scalars, floor precision within
−15 to 15 and default to two places. Explicit empty `DOLLAR` precision gives
zero places. Excel can return `#NUM!` on scaling overflow and `#VALUE!` for
extreme finite currency amounts.

`TEXT` formats editable worksheet scalars with literal pictures up to 128
characters. `IF`, `IFERROR`, `IFNA` and `CHOOSE` can select eligible pictures.
Arbitrary format text and other codes require loss permission.

| Picture | Supported forms |
| --- | --- |
| Number | Decimals, grouping, scaling, percentages, scientific notation, quoted affixes, sign and zero sections, and two-section negative thresholds. |
| Calendar | Default epoch with the Julian-to-Gregorian cutover. Supports `yyyy-mm-dd`, `yyyy/mm/dd`, `dd.mm.yyyy`, both slash orders with two- or four-digit years, `yy`, `yyyy`, `mmm`, `mmmm`, `ddd`, `dddd` and `NNNN`. Names and separators follow the editor locale. Excel parses date text with Microsoft 365 regex functions. |
| Clock and elapsed time | Hours, minutes, seconds, AM/PM and up to nine fractional second digits. Standalone `[hh]:mm:ss` and similar pictures show signed elapsed time and give `#FMT` above 4,294,967,295 seconds. A full date and a space or quoted or escaped `T` can prefix the clock. In a combined picture, brackets stay visible. A date prefix or potentially nonnumeric operand requires the default epoch and qualified two-digit year window. |
| Mixed fractions | One to three `?` positions on each side in `# ?/?`. A fixed denominator such as `# ?/16` accepts 1–9999 without leading zeros. Both keep Calc padding, rounding and `#FMT` at magnitudes of 2³² or greater. Editable inputs require the same date-system settings for date-text coercion. Excel uses Microsoft 365 array functions for variable denominators. |

`COM.MICROSOFT.TEXTJOIN` and `COM.MICROSOFT.CONCAT` accept scalars and rectangles.
Unions and 3-D ranges require loss permission. `TEXTJOIN` allows a rectangular
delimiter, a scalar skip-empty flag and 252 text arguments.

Whole-cell Calc `TEXTJOIN` with a literal text delimiter and `TRUE()` or `FALSE()`
flag accepts literals, direct local cells and ordered local ranges. Its
single-cell array keeps each range editable and preserves blanks, error order
and Boolean `1` or `0`. Other rectangular fields use native Boolean coercion.
Multiple-field translations over 8,192 characters keep the native formula
with loss permission.

The same fields work in whole-cell `IF`, `IFERROR` and `IFNA` within the
8,192-character combined limit. `IF` tests a direct local cell with `ISBLANK`,
`ISERROR` or `ISNA`, with eligible `TEXTJOIN` or literal text in either arm.
`IFERROR` and `IFNA` take an eligible `TEXTJOIN` first and either eligible
`TEXTJOIN` or literal text as fallback. A direct local-cell fallback needs
loss permission because deletion and reopening can change its type.

`CONCAT` reads in row order, treats omissions as empty text and supports more
than 253 arguments. Editors control text coercion and length. Generated
`LET` keeps operand order for `CONCAT`, `TEXTJOIN` and `CONCATENATE`. Conditional
character offsets, concatenation and reductions such as
`SUM(LEN(...), LEN(...))` can share a scope. `EXACT` returns a live logical.

`ORG.LIBREOFFICE.REGEX` supports live worksheet text and match positions.
General patterns require Microsoft 365 regex functions in Excel. Patterns cover case-sensitive
literals, ranges, nested unions, intersections and differences, common Unicode
properties, groups, alternation, quantifiers and anchors. Replacements can use
numbered and named captures. `IF`, `IFERROR`, `IFNA` and `CHOOSE` can select
authored patterns and replacements.

Later matches generally require a consuming pattern or the empty pattern.
A standalone `REGEX` with direct subject and occurrence cells, a literal
consuming pattern and optional literal replacement checks the raw numeric
range and truncates toward zero before selecting a match.
For a standalone call on a live cell, bare `^`, `\A` and `\z` also allow a
direct live occurrence or `g` flag cell, with plain literal replacement text
when supplied. The same anchors support a literal `g` or second occurrence.
A second replacement keeps the text and a second extraction gives `#N/A`.
Bare `$` and `\Z` accept the same direct occurrence or flag cell.
They match at the end and before a final line terminator, with CRLF counted together.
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

Standalone Calc `COUNT` counts logicals in direct local cells and ordered local ranges.
It skips blanks, text and errors. Separate arguments and members of one explicit local
union (`~`) count independently, including repeats and overlaps. Deleting a complete union
member makes the count zero.

| Whole-cell use | Supported operands and results |
| --- | --- |
| Arithmetic | Negate one direct reference or union count, or combine it with a numeric literal using `+`, `-`, `*` or `/`. The binary operations also accept two direct local union counts. |
| Boolean comparison | Compare two direct local union counts, or a direct count with a nonnegative integer through 2^53 in either order. Two-union arithmetic and comparisons allow optional parentheses. |
| `IF` on a comparison | One direct reference or union count allows scalar literals, direct cells and literal errors. Separate arguments qualify for text literals or `TRUE()`/`FALSE()` branches. A two-union comparison accepts two text or two Boolean literals. |
| `NOT`, `N` | Negate a complete two-union comparison or convert it to 1/0. |
| `AND`, `OR` | Combine exactly two comparisons, each over two unions. Either Boolean result can drive `IF` with two text, two Boolean or two numeric literals, text and either `NA()` or `1/0`, those two errors, or a numeric literal and `N(cell)` on a direct local cell. |

Only the selected `IF` arm supplies a result, including `#REF!` for a deleted `N(cell)`
reference. With numeric or live-cell arms, Calc can show a selected number as logical
after deleting a separate argument and reopening.

Excel drops a deleted separate argument immediately. Calc shows `#REF!` until reopen.
Lossy whole-cell `IFERROR(COUNT(...), literal)` counts logicals in separate direct local
references and accepts a text or signed numeric fallback. After deletion Excel can return
the surviving count while Calc selects the fallback. Translations over the XLSX formula
length limit use native `COUNT` with loss permission.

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

`SUMPRODUCT` evaluates computed operands once and sums products at matching positions.
Mismatched dimensions give `#VALUE!`. Logicals count as 1/0, blanks and text
as zero, and errors propagate beside a zero factor. A live depreciation slice
skips the entire position when it contains text, including any error there.
Arithmetic and comparisons retain array evaluation and scalar broadcasting.
Rectangular constants fit within the 255-argument and formula limits. Wide
calls keep literals and references direct and split computed operands across
`LET` scopes, which pinned Calc can reject in compound formulas. With a numeric
literal as its other argument, an outer `SUMPRODUCT` keeps a wide call live in
literal addition or the true arm of a scalar `IF` with a numeric literal or
qualified error as the alternate result.

`SUBTOTAL` takes literal codes 1–11 or 101–111 and explicit same-sheet references.
Both groups skip mapped filter-hidden rows and nested subtotals. Codes 101–111
also skip manually hidden rows. With codes 1–11, XLSX's shared hidden flag can
lose the distinction. Manually hidden rows inside a mapped AutoFilter or
filter-hidden rows outside it require loss permission and keep the saved value.

`COM.MICROSOFT.AGGREGATE` accepts literal COUNT (2), COUNTA (3) and SUM (9),
literal options 0–7, and one ordered rectangle on the formula sheet. Use
explicit range syntax such as `A2:A2`. Excel counts logicals as 1/0 in numeric
reductions and reads cells in column order. Single-cell INDEX ranges preserve
visibility and nested exclusions. Calc retains explicit range identity even
after a shrink and reopen. A later manual hide overlapping a live filter can
change upstream `SUBTOTAL` results in Excel.

Option 6 maps complete scalar formulas over one ordered local rectangle to a
single-cell XLSX array. The rectangle must fit in 1,048,576 positions. The
sample counts logicals as 1/0, includes hidden and nested numbers, and skips
errors. Excel can round subnormal values to zero. Growth past the limit gives
`#VALUE!` in Excel, except for variance and deviation functions below.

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

Both quartile functions use the median for quartile 2. Other quartiles and
percentiles interpolate between neighboring ranks.

With a saved `[#REF!]` sample, QUARTILE.INC reports an invalid argument for
invalid numeric selectors and the broken reference otherwise. PERCENTILE.INC,
PERCENTILE.EXC and QUARTILE.EXC accept a direct local cell, numeric literal or
`NA()` selector. QUARTILE.EXC also accepts a local cell plus zero. Invalid
numeric selectors report an invalid argument. The exclusive functions
propagate selector errors. After live deletion, XLSX can retain a selector
error while reopened ODS reports the deleted reference.

Other function codes, bare data cells, computed ranges, multiple areas, defined
expressions, validation rules and authored arrays require loss permission.

### Statistical formulas

`FREQUENCY` uses `LET` and dynamic arrays for live worksheet and array inputs.
It keeps fixed rectangles, counts inclusive column bins in authored order and
puts overflow in one count. The first duplicate bin gets the boundary count.
Empty bins return one count. Referenced blanks and text are skipped, logicals
count as 1/0 and bin errors take precedence over data errors. Both arguments
accept bracketed lists with repeats and cross-sheet areas. Lists exceeding one
XLSX column, standalone horizontal bins, 3-D areas, computed list members,
defined expressions and validation rules need loss permission.

Excel numeric aggregates generally skip referenced blanks, text and logicals.
They coerce direct logicals and numeric text and propagate errors. A-functions
skip blanks and count text as zero and logicals as 1/0. Scalar selectors need
loss permission for direct areas and unions.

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
use Calc’s approximate floor. Excel can differ or give `#NUM!` at large counts.
Hypergeometric arrays use `MAP`, which can give `#NAME?` in pinned Calc.

Percentile, quartile, rank, percent rank, geometric, harmonic and trimmed means,
and A-functions accept ranges, rectangular constants and separate sample areas
in unions. `MODE`, `PERCENTRANK`, `GEOMEAN` and `HARMEAN` need loss permission
for 3-D samples and embedded unions.

| Formulas | Sample and selector rules |
| --- | --- |
| `MEDIAN` | Nonempty argument. Empty numeric samples give `#NUM!`. |
| `MODE` | `MODE.MULT` gives the smallest tied mode or `#N/A` without repeats. Counts logicals as 1/0 and omitted arguments as zero. Skips text and blanks in ranges, names, arrays and unions of separate references. Direct text gives `#VALUE!`. Live samples use `LET` and may use `SEQUENCE`. |
| `SMALL`, `LARGE` | Two nonempty arguments. Scalar ranks can use reductions such as `SUM(area)`. `SMALL` floors rank and `LARGE` rounds away from zero. Invalid ranks or empty numeric samples give `#NUM!`. |
| `PERCENTILE`, `QUARTILE`, `COM.MICROSOFT.PERCENTILE.INC`, `COM.MICROSOFT.PERCENTILE.EXC`, `COM.MICROSOFT.QUARTILE.INC`, `COM.MICROSOFT.QUARTILE.EXC` | Scalar selectors, with quartile indices rounded down before validation. |
| `RANK`, `COM.MICROSOFT.RANK.EQ`, `COM.MICROSOFT.RANK.AVG` | Scalar value and order. Descending for omitted or zero order, ascending otherwise. `RANK.AVG` averages ties. Other forms use the first tied rank. Direct sample text stays text. |
| `COM.MICROSOFT.MODE.SNGL` | Keeps a complete scalar Calc formula over one explicit local sample column in an editable one-cell XLSX array formula. Tied modes return the first occurrence. Logicals count as 1/0, range text and blanks are skipped, and no repeated value returns `#VALUE!`. The first sample error is retained. |
| `COM.MICROSOFT.MODE.MULT` | Keeps an authored vertical Calc array over one explicit local sample column within the XLSX formula-size bound. Tied modes follow their first occurrence. Unused rows show `#N/A` when several modes tie, and one mode fills the block. The function counts logicals as 1/0, skips range text and blanks, returns `#VALUE!` when no value repeats, and retains the first sample error. |
| `PERCENTRANK`, `COM.MICROSOFT.PERCENTRANK.INC`, `COM.MICROSOFT.PERCENTRANK.EXC` | Scalar value and precision. Default precision is three significant digits. Round explicit precision down, then require at least one. Interpolates between distinct neighbors, uses the first exact tie and gives 1 for a singleton match. |
| `GEOMEAN`, `HARMEAN` | `LET` checks errors before the domain. Requires at least one number. Direct text gives `#VALUE!`. `GEOMEAN` accepts nonnegative values and gives zero if any is zero. `HARMEAN` requires positive samples and scales reciprocals. |
| `TRIMMEAN` | Also accepts contiguous sheet spans and trims equally at both ends. `LET` validates the scalar cutoff in [0, 1) before reading the sample. Cross-sheet unions use `TOCOL` and `VSTACK`. Stacks over the XLSX row limit and 3-D union members require loss permission. |
| `STDEV`, `VAR`, `STDEVP`, `VARP` | Nonempty arguments. Sample variants use `n-1` with at least two numbers. Population variants use `n` with at least one number and return zero for a singleton. |
| `AVEDEV`, `DEVSQ` | Mean absolute and summed squared deviations from the mean, respectively. Use population sample and coercion rules and return zero for a singleton. |
| `STDEVA`, `STDEVPA`, `VARA`, `VARPA`, `AVERAGEA`, `MINA`, `MAXA` | Use the A-function text and logical rules above. |
| `SKEW`, `SKEWP`, `KURT` | Sample and population skewness need three or more numbers, adjusted excess kurtosis four or more. `SKEWP` maps to `SKEW.P`. Excel gives `#DIV/0!` for inadequate counts or zero spread. |

Saved caches survive conversion. On recalculation, Calc can include referenced
logicals, reject direct numeric text, return zero for empty deviations or give
`#VALUE!` for invalid `SMALL` and `LARGE` ranks. Calc can lose precision for nearby
large values. Excel can round large midpoints or overflow finite results. Empty
samples and zero spread can differ by editor.

Paired statistics and t, F and chi-square tests need loss permission for explicit
unions and sheet spans. Shape mismatches usually give `#N/A` in regression and
correlation and `#VALUE!` in depreciation slices and `SUMX`. `SUMX` accepts
rectangular constants. Depreciation slices, `SUMX2MY2` and `SUMX2PY2` skip blank
or text pairs and count logicals as 1/0. `SUMXMY2` coerces numeric text before
squaring differences, using the editor’s rules.

| Functions | Sample and error rules |
| --- | --- |
| `CORREL`, `PEARSON`, `COVAR`, `SLOPE`, `INTERCEPT`, `RSQ`, `FORECAST`, `STEYX` | Correlation, population covariance and regression. Both dimensions must match. `FORECAST` needs a scalar prediction. Live depreciation slices give `#VALUE!` for empty samples or fewer than three `STEYX` pairs. |
| `PROB` | With loss permission, retain a complete Calc worksheet formula over two explicit local columns of equal height. Each bound is a local cell or numeric literal. Omit the upper bound for an exact match. Reversed bounds are ordered and both bounds are inclusive. XLSX keeps the ranges editable. Excel reports `#VALUE!` for Calc’s invalid range-entry error (`Err:502`), and probability sums near the acceptance limit depend on the editor’s arithmetic. |
| `TREND`, `GROWTH` | With loss permission, keep one linear or exponential prediction from a direct local cell or numeric literal over two equal-height direct local columns. An authored array uses direct local training and prediction ranges. With one explicit predictor, a row of prediction points can use column-oriented training data, and a column can use row-oriented data. With multiple predictors, the training rectangle matches the response length and the prediction rectangle has the same predictor count, up to 64. Each observation in the prediction rectangle produces one value in the authored array. For one predictor, omission uses `1..n`, and omitted prediction points reuse the training predictor and its extent. Omit the intercept flag or supply a logical literal. The live numeric fit uses the native function. Singular fits can differ, and Excel can return `#VALUE!` for logical prediction points or error-valued inputs. A deleted training range retains `#REF!` in XLSX. Calc can reopen ODS with `Err:502`, or `Err:504` for a vector fit. A deleted prediction range retains `#REF!` in XLSX. Calc can reopen an ODS with `Err:502` when the prediction axis differs from the training axis or there are multiple predictors. |
| `LINEST`, `LOGEST` | With loss permission, retain one authored coefficient row, or an exact five-row statistics block with `TRUE()`. Up to 64 slopes or exponential bases appear in reverse predictor order, followed by the constant. Use a direct local response row or column and a predictor rectangle with the same observation count on that axis. An omitted or empty predictor uses `1..n`. The intercept defaults to `TRUE()` and accepts logical literals. Fit and deleted-range errors can differ between editors. |
| `TTEST`, `COM.MICROSOFT.T.TEST` | One- or two-tailed paired, pooled or Welch tests with approximate flooring of scalar selectors. Unpaired samples can have different shapes. Matching paired ranges skip a pair with a missing member, including errors in its partner. |
| `FTEST`, `COM.MICROSOFT.F.TEST` | Two-tailed equal-variance test over independently shaped rectangles. Each sample needs at least two values and positive variance, or gives `#VALUE!`. Variance overflow gives `#NUM!`. Scaling retains subnormal variances. |
| `LEGACY.CHITEST`, `COM.MICROSOFT.CHISQ.TEST` | Right-tail test for paired actual and expected frequencies in matching rectangles. Shape sets degrees of freedom. Skip pairs with a blank member. Text gives `#VALUE!` and zero expected frequencies give `#DIV/0!`. Logical values count as 1/0. Scaling handles subnormal squared differences and expected literals. A finite statistic gives zero when the probability underflows. |
| `ZTEST`, `COM.MICROSOFT.Z.TEST` | One-sided upper tail. At least two numbers, including every union occurrence. Omitted population deviation uses the positive sample estimate. Empty or nonpositive supplied deviation gives `#VALUE!`. Direct and absolute named spans follow sheet insertion and removal. Excel needs three-dimensional `HSTACK`. |

T, F and Z tests skip text and blanks and count logicals as 1/0. Z-test scaling
protects the mean and variance, and direct upper-tail evaluation retains small
probabilities. Exact signed accumulation keeps cancellation remainders with a
small supplied deviation. Array and formula limits can force scaled summation.
Calc uses ranked retrieval. Excel rounds subnormal worksheet values to zero.

### Calendar and duration formulas

Clock extraction, `DATE` and calendar extraction evaluate each live scalar
once with `LET` (Excel 2021, Microsoft 365 or equivalent). Multi-cell and
whole-axis operands need loss permission. Blanks supply 0, logicals supply
1/0, and empty text and errors propagate. Editors parse locale-dependent text.

Calendar formulas use the ODF epoch 1899-12-30 and Gregorian years 1–9999,
subject to the bounds below. Truncation is toward zero. Other epochs require
omission. `DAYS` and calendar extraction need the default null year.
`DATEDIF`, `DAYS360`, `YEARFRAC`, business-day functions, month shifts and
Calc calendar add-ins other than `EASTERSUNDAY` also need it for possible text operands. The
[calendar dependency guard](#calendar-and-number-formats) applies to early typed dates.

| Function | Mapping and bounds |
| --- | --- |
| `TIME(hours;minutes;seconds)` | `hours/24 + minutes/1440 + seconds/86400`. Fractional, negative and multi-day inputs avoid wrapping and truncation. |
| `HOUR(value)` | Hours 0–23 from the fractional day, including negative and multi-day serials. ISO fractional seconds stay within their hour. |
| `MINUTE`, `SECOND` | ODF nearest-second rounding (half ties away from zero) with 0–59 results, ISO field precision and large serials. |
| `DATE(year;month;day)` | Truncates fields and rolls months and days across years. Results outside 1582-10-15–9999-12-31 give `#VALUE!`. Years 0–99 use the 1930–2029 default window or an explicit positive null year through 9999. |
| `TODAY()`, `NOW()` | Live local date or date and time. |
| Calc `EASTERSUNDAY(year)` | Computes Gregorian Easter from a scalar year in 1583–9956. Whole years use Calc integer coercion and years 0–99 use the saved null-year window. Excel can calculate negative results as numbers but cannot display them in date-formatted cells. |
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
range. Complete three-argument Calc `NETWORKDAYS` formulas with two local date
cells use a single-cell array to evaluate a multi-cell holiday column. The
column can be an explicit range or a fixed range referenced by an unshadowed
workbook name. Ranges skip blanks and text, though Calc can count
numeric text in ODS `WORKDAY`. The `COM.MICROSOFT.NETWORKDAYS.INTL` and `COM.MICROSOFT.WORKDAY.INTL`
aliases take a live weekend code or Monday-first mask before holidays.
Complete Calc `NETWORKDAYS.INTL` formulas with two local date cells and a
local weekend cell use a single-cell array for an explicit multi-cell holiday
column or a fixed column referenced by an unshadowed workbook name.
`WORKDAY.INTL` floors starts, offsets and holidays. Complete Calc formulas with
local start, offset and weekend cells use a single-cell array for a multi-cell
holiday column. An explicit range or a fixed range referenced by an unshadowed
workbook name supplies the column. Alias holiday arrays also accept numeric text,
ISO dates and timestamps, and empty strings.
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

**Conditional aggregates.** Explicit ranges take numeric and logical literals, numeric
comparisons, empty strings and whole-cell text equality or inequality. Names and validation
helpers need fixed sheets and axes. Single-cell arrays distinguish numbers, text, logicals,
blanks and errors.

`SUMIF` and `AVERAGEIF` default to the criteria range. Explicit value ranges resize
from their top-left cell to the criteria shape, clipped to the grid. Standalone literal
`COUNTIF` over a direct bounded local area returns zero for a live range with no matches
and retains `#REF!` after full deletion if the guard fits the XLSX formula limits.

| Functions | Range and result rules |
| --- | --- |
| `COUNTIFS`, `SUMIFS`, `AVERAGEIFS`, `COM.MICROSOFT.MINIFS`, `COM.MICROSOFT.MAXIFS` | AND up to 127 pairs over equal-shaped ranges. |
| Literal conditional averages | Skip blanks, text and logicals (Calc can count logicals). Selected errors propagate. No numbers gives `#DIV/0!`. `LET` shares the match mask. |
| `MINIFS`, `MAXIFS` | Skip blanks and text, count logicals as 1/0 and propagate selected errors. Return zero when no number or logical matches. |

Calc `COUNTIF` can use `N(local cell)` for live numeric equality over a direct local
row, column or rectangle of multiple cells. It compares numbers and logicals, skips
blanks, text and range errors, and
checks a criterion error before `#REF!` for a deleted range. With loss permission,
explicit `"="&N(local cell)` in standalone `COUNTIF` over multiple cells in a
direct local row, column or rectangle also matches text in Calc's exact numeric
spelling. The live threshold must be an exact integer of magnitude below 2^53
or match the binary value of a multiple of 0.01 with magnitude below 10^12. Text uses the active editor's decimal
separator. Other live thresholds return `#N/A`.
Unsupported areas and uses of this criterion in other functions keep the saved result.

With loss permission, standalone Calc `COUNTIFS` pairs two bare `N(local cell)`
criteria over equal-shaped direct local rows, columns or rectangles of multiple
cells. Standalone Calc `SUMIFS`, `AVERAGEIFS`, `MINIFS` and `MAXIFS` use the same
typed equality and require a direct local value area of the same shape. All four
use selected numbers and logicals, skip blanks and text, and return the first
selected error in column order. Sums and averages use compensated arithmetic.
When no selected value is numeric or logical, sums and extrema give zero and
averages give `#DIV/0!`. The three areas can cover up to 1,048,576 positions each.
A matching area grown past that limit returns `#VALUE!`. Each threshold is
checked before its own range, in reverse authored order. Excel uses
`#VALUE!` for unequal ranges where Calc reports `Err:502`.

An ordered live criterion joins `"<"`, `"<="`, `">"` or `">="` with `N(cell)`.
Blank and text thresholds become zero. Comparisons use Calc's rendered precision,
including the upper finite scientific decade, and approximate outside exact integers
below 2^53. Excel can flush subnormal inputs to zero.

| Live ordered profile | Ranges and criteria |
| --- | --- |
| `COUNTIF` and `SUMIF` | Direct columns. An explicit `SUMIF` value column needs equal height. |
| Calc `SUMIF` with omitted values, and Calc `AVERAGEIF` | With loss permission, one direct local column supplies criteria and values. The implicit sum uses compensated summation and returns zero for no matches. |
| `COUNTIFS`, `SUMIFS`, `AVERAGEIFS` and Calc extrema aliases | With loss permission, one ordered threshold and one numeric literal over equal-height direct local columns. `AVERAGEIFS` supports either criterion order and propagates selected errors after a one-row shrink. |
| Calc `SUMIFS`, `AVERAGEIFS`, `MINIFS`, `MAXIFS` | With loss permission, one to three ordered thresholds over equal-height direct local criteria and value columns. |
| Calc `COUNTIFS` | With loss permission, two or three ordered thresholds over equal-height direct local criteria columns. |
| Calc `COUNTIFS`, `SUMIFS`, `AVERAGEIFS`, `MINIFS` and `MAXIFS` | With loss permission, one ordered threshold and one bare `N(local cell)` equality in either order. Criteria ranges use aligned direct local columns, rows or rectangles. Value reductions require a matching local value area with up to 1,048,576 positions. |

Ordered Calc averages, implicit sums, direct-column sums and supported extrema
skip text and blanks and count logicals as 1/0. The ordered averages, implicit sums and
direct-column sums use compensated summation. Averages
give `#DIV/0!` with no matched number or logical, and extrema give zero. Averages and the
direct-column sums and extrema propagate the first selected value error, including
after a one-row shrink in the direct column profiles.

Single-threshold Calc sums, averages and extrema check a threshold error before deleted
or unequal ranges. Multiple ordered thresholds are checked in reverse authored order, with
each threshold error before its own missing range. With three criteria, a size mismatch
between the last two criteria ranges precedes an error in the first threshold. Excel gives `#VALUE!` for unequal
ranges where Calc gives `Err:502`. Deleted criteria give `#REF!` in XLSX. Calc can reopen
deleted criteria in the ordered profiles above as `Err:504`. Generated formulas must fit
the XLSX size and nesting limits.

Wildcard `COUNTIF` and `SUMIF` need loss permission. They use one editable local criterion
cell in whole-cell wildcard mode and bounded local criteria and sum areas of matching
shape. Matching and coercion follow the editor. Deleted references give `#REF!`, and
Calc can reopen a deleted `SUMIF` input as `Err:504`. Other dynamic criteria,
locale-dependent coercion, unqualified tilde escapes, ordered text criteria and 3-D
ranges require loss permission.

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
| Live first or last exact lookup | With loss permission, complete Calc `XMATCH` and `XLOOKUP` accept `IF(local cell,1,-1)` or its reversed branches as the search mode. The key and any fallback are direct local cells. The search and any return range are direct local rows or columns, with the same axis and length. The mode error precedes reference and key errors. XLSX retains `#REF!` for removed ranges and reports `#VALUE!` for invalid direction text or unequal ranges. Calc can report `Err:509` after removal and reopen removed ranges with `Err:504`. |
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
| Direct-cell `SEARCH` positions | Read an explicit UTF-16 start and return a character position, including after Calc resave. In wildcard mode an intact supplementary pair is one character and a start inside it leaves one wildcard-matchable unit. Needs Microsoft 365 Excel with `LET`, `SEQUENCE`, `MAP` and `SCAN`. Supplementary wildcard matching also needs `REGEXREPLACE`, `REGEXTEST` and `REGEXEXTRACT`. In literal and wildcard modes, a whole-cell `IFERROR` can use this mapping with `SEARCH` as its first argument and a numeric literal fallback. A whole-cell `ISNUMBER(SEARCH(...))` also keeps the same position-aware match test. The needle can be a direct cell or nonempty literal. Calc can return different wildcard positions or match results around line feeds after opening XLSX. Excel can miss multi-character case folds that Calc finds. |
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

An ordinary Calc worksheet formula can keep a local alias bound to an earlier
local name for a fixed rectangle on another worksheet, even when a workbook
name has the same spelling as the alias target.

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

Whole-cell links keep URI and internal cell, range or name targets, titles and supported formatting.
Relative URIs rebase to the outer document. Targets stay unopened. Numeric and formula values and
labels survive. Links require valid, unnested anchors. Simple-link type is optional. Repeats share
ranges within the 65,530-record sheet limit.

With loss permission, partial or differing anchors can use the first usable target. Unmapped targets,
including package-member links, self-queries and XML base overrides, keep only their labels.

### Pictures

Manifest PNG, JPEG and SVG bytes survive, including recognized unreferenced members. Validation
rejects missing members, malformed containers and unsafe SVG roots without decoding pixels or
resolving resources. The first supported alternative wins. SVG uses Office 2019+ binding and the
first later PNG or JPEG fallback when available. Older editors can omit SVG-only pictures.

Sheet frames use absolute anchors. Cell frames use one or two cell anchors. Explicit endpoints
override extents. Repeats shift relative axes and get unique IDs. Stack ties follow source order.
Names, alt text and inherited mirrors survive. With loss permission, missing geometry uses raster
dimensions and aspect ratio or omits SVG-only frames.

Inherited opacity supports resets and scales alpha from 0 to 100% in 0.001% steps. PNG/JPEG crops
keep signed insets to 0.001% of source size with physical density and no EXIF. `fo:clip="auto"`
resets. Empty crops fail. SVG, EXIF or missing density need loss permission to drop crops. Fixed
absolute pictures on LTR sheets keep ordered translations and rotations. Other anchors, groups,
scaling and shear need loss permission.

Raster defaults use standard color mode, 100% gamma, zero brightness, contrast and channel
adjustments, and no inversion. Active adjustments need loss permission. Fixed ungrouped sheet
watermarks can keep opaque 8-bit RGB PNG bytes and use editable brightness and contrast with a
direct automatic style, full opacity, and no parents, conflicting effects, ancillary chunks,
interlace, crop or transform. External images, unsupported objects and picture links also need
loss permission.

### Shapes and groups

Groups with positive extents retain nesting, order, geometry and metadata.
With loss permission, Calc’s `drawooo:display="none"` keeps a top-level,
fixed worksheet group or its direct rectangular member hidden and editable.
Showing the group keeps a separately hidden member hidden. Calc can lose
the group’s separate print restriction after a visibility-only edit and resave.
The whole group uses a sheet, fixed-cell or resizing-cell anchor. Empty or
collapsed groups, group effects and independent child anchors require loss permission.

Editable primitives include plain and circular-corner rectangles, circles,
ellipses and straight lines. Center/radius and bounding boxes are supported.
Bounds round to EMUs, including explicit zero sizes and negative positions. Shapes share picture
anchors and repeats. Solid or absent fills and strokes retain RGB, opacity
and width. Unqualified default paint and elliptical corners require loss
permission. Excel retains editable corner guides. Calc can render them differently.

Lossy conversion preserves an editable two-color linear gradient on a plain,
fixed worksheet rectangle when Calc saved matching drawing and insertion
paint. The colors and angle remain editable. A whole-percent flat fill border
below 100% becomes the first stop position. The independent border setting,
named gradient palette and reusable insertion paint are omitted and diagnosed.

With loss permission, automatic labels on fixed, opaque, ungrouped worksheet
rectangles can use the native fill-dependent text color. Explicit label RGB
stays fixed. Calc can turn the automatic color into a fixed color on resave.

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
Automatic line height uses font metrics. Qualified horizontal left-to-right
labels preserve direct fixed line spacing and whole percentages in worksheet
text boxes, including a return to normal spacing. Fixed spacing rounds to
hundredths of a point. Minimum, additive and font-independent spacing need
loss permission. Excel applies explicit pair kerning and resets. Calc can ignore
them on XLSX import. Physical letter spacing and `normal` resets stay editable
in direct spans and plain label paragraphs of ungrouped sheet-anchored text
boxes with explicit dimensions. The automatic style must be exclusive to
these labels. Spacing on the drawing or its insertion style still needs loss
permission. Automatic spacing between scripts and tracking outside this scope
need loss permission.

Direct automatic paragraph styles exclusive to fixed, ungrouped worksheet
text boxes retain a physical left margin in horizontal left-to-right labels.
Each paragraph can also carry a first-line or hanging indent when its left
margin is positive and the first line starts within the text body. Paragraph
margins are separate from the text-box insets. Direct physical spacing before
and after these paragraphs stays editable and rounds to hundredths of a point.
Pinned Calc uses the larger of adjoining paragraph margins.
Positive right margins and first-line indents at zero left margin need loss
permission. Pinned Calc can apply them on XLSX import but drops them on resave.

Editable shape labels retain fixed underline colors for single and double
solid lines, including a local return to the text color.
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
dimensions or cell endpoints. Lossy conversion can retain automatic height for an
ungrouped, sheet-anchored, fixed-width text box with one wrapping LTR paragraph
and no explicit size bounds. The native box can shrink below the source’s saved
minimum after edits. Other auto-growth settings keep the saved dimensions and
require loss permission, as do linked boxes, nested lists or tables, and size
constraints.
Calc can drop text-box flags and empty insertion defaults on save.
The decorative flag on an ordinary fixed worksheet text box uses native
accessibility metadata when its automatic graphic style is exclusive to such
boxes. Ordinary false keeps alternative titles and descriptions. Decorative
true with alternative metadata requires loss permission. Excel clears that
metadata when a native shape is marked decorative after opening.

An ungrouped fixed worksheet rectangle with Calc’s `drawooo:display="none"` stays
hidden and nonprinting in the XLSX with loss permission. Strict conversion
still reports the unsupported display policy. Calc can lose the independent
print restriction after a visibility-only edit and resave. Screen-only and
printer-only shapes still need loss permission.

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

Automatic worksheet-linked open-high-low-close stock charts without a legend keep the four
live series, their category and label ranges, and opaque rise, fall and high-low paint.
High-low-close plots and chart-local stock data require loss permission.

A volume and stock chart can add one volume column series on the left axis and four price
roles on the right axis when the right axis has both linear bounds. Text categories and
source-linked dates remain editable. An explicit range rebind can switch the date axis to
category mode in Calc. Automatic price scaling, legends and other combined stock plots
require loss permission.

Inline and manifest-declared charts remain editable. Values and series names can bind to any
authored worksheet. Plots include hidden cells by default and can exclude them. Errors stay in their cells.

Manifest-declared bars, columns, automatic lines, areas, scatter, bubble and radar charts, and single-series
clockwise pies or doughnuts can use an editable chart-local table. An automatic clockwise
doughnut without a legend can keep two rings from a column-oriented local table when
the source puts its first series on the outside. Categories and series names use text literals.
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
  Automatic unmarked line and filled plots keep qualified opaque paint. Automatic line and
  marker-only plots keep editable square or diamond markers of equal width and height.
  Connected series retain separately editable solid lines with the same initial color as their markers.
  Calc recolors both when the series color changes. An Excel line-color edit can leave marker paint unchanged.
  With explicit gaps and a declared value axis, two connected marked series keep independent
  blank positions across at least four categories, including wholly blank series. A blank
  breaks the line at its spoke. With an automatic value scale or one fixed from zero to a positive
  maximum, the explicit zero policy plots missing points at zero and keeps their values blank.
  Excel can write `#N/A` for blanks when code reassigns a series array.
  These plots require loss permission because Calc can reverse the spokes on XLSX resave.
  The initial spoke order and editable values survive conversion.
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
  Automatic worksheet-linked clustered columns can use one series per value axis with shared
  text or date categories and default spacing. Primary columns come first. The two groups overlap
  at each category and keep separate value scales. The date axis uses an implicit hidden mirror.
  Date captions can use the worksheet format or their own fixed date format. In the default
  calendar, either bound can be fixed to a whole date from March 1900 onward. Major and minor
  spacing can independently be automatic or fixed in whole days, months or years, with the
  same unit when both are fixed. Automatic tick density depends on the editor’s chart layout,
  including the space taken by value-axis titles. Mixed units, authored side-by-side separation
  and other dual-axis layouts require loss permission.
- **Areas** use categories at tick marks, solid fills and outlines, and overlapping, stacked or
  percentage grouping. Blanks default to zero, with gaps allowed in overlapping areas. Rotation,
  gaps in stacks and connecting across blanks require loss permission.
- **Lines and XY scatter** accept unequal lengths. Lines can number categories implicitly. Scatter
  uses numeric axes and separate X and Y ranges, with optional reuse of the first X range.
  Two worksheet-linked scatter series can use shared or independent X ranges and separate value
  axes. Each series has one X value per Y value. The plot uses automatic layout with an implicit
  hidden X axis. Each bound and the major interval on the visible forward linear X scale can
  be automatic or fixed. A forward logarithmic X scale uses base 10, two fixed positive bounds
  and automatic major spacing. Minor spacing remains automatic.
  Unstacked lines and scatter allow gaps, connections or zeros for blanks, defaulting to gaps
  and connections respectively. Automatic worksheet-linked unstacked lines can use two independent value
  axes. Primary series precede secondary series, and both groups use one equally sized category
  range through a hidden category mirror. A source-linked date range can use automatic spacing
  or intervals in whole days, months or years when the source leaves the hidden category mirror
  implicit. The major and minor intervals can be set independently and use the same unit when
  both are fixed. Mixed units and independently visible category axes require loss permission.
  With loss permission, a single-scale cubic spline keeps its live calendar axis when
  bounds and minor spacing are automatic. Its major interval can be in whole years,
  or in whole days or months with the matching explicit base unit. Native smoothing
  approximates the spline. Calc can clip part of the curve when dates are crowded
  within a wide span.
  Stacked and percentage lines require `chart:treat-empty-cells="use-zero"`. With loss permission,
  other stack policies use zero and rotated lines keep horizontal categories.
- **Column and line combinations** keep ranges, paint and markers for clustered or stacked columns
  followed by ordinary lines. Automatic clustered columns and straight lines on one value axis
  can share an editable worksheet date range and a source-linked date axis. One primary column
  series and one straight secondary line series can share that range through an implicit hidden
  category axis. Two fixed date intervals on this layout must use the same unit. Secondary lines
  retain independent value scaling, ticks, title and format. Both value axes can share one live rectangular category range for clustered
  columns and lines with one direction and matching point counts. Loss permission omits the chart
  for hierarchical categories with stacks, horizontal plots, percentage stacks or interleaving.
  Automatic clustered columns followed by lines can use a column-oriented chart-local table.
  Solid line overlays keep series-level square or diamond markers when the source marker fill
  matches the line color. The editor supplies the marker outline. One square or diamond point
  override per marked line keeps its own shape and size using the series marker paint. Explicit
  gaps keep blank positions, including an empty line series. Both value axes keep independent scales and number
  formats. The chart data stays editable apart from the worksheet.
- **Radar** requires categories and equally sized values. It keeps solid outlines, filled-radar paint
  and opacity, marker and point overrides, and independent axis directions. Blanks allow gaps, zero
  or spans. Stacks and axis titles require loss permission.
- **2-D bubbles** require equally sized X, Y and size ranges, and later series can reuse the first
  domains. Bubbles need both coordinates and a positive size. Solid fills and outlines survive.
  In a two-series chart-local bubble, one Y range can be entirely blank when its X and size
  ranges are complete and the other series has a plotted point.
  Excel keeps the blank slots through save and reopen. When Excel automation reassigns the
  Y array, its next save can write #N/A at the remaining blank positions.
  A worksheet-linked or chart-local series can show just its title above or at the center
  of each bubble. Point captions, other fields and positions, point paint, separate
  categories and alternate blank policies require loss permission.
  An automatic plot can use a column-oriented chart-local table with independent X, Y and
  size ranges, each containing at least one number. Numeric blanks keep their positions and
  zero and negative sizes remain editable. Those points stay unplotted. Each series title
  comes from its size column.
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
  formats or live worksheet linkage. The plot supplies linked percentage scales. Automatic
  unstacked worksheet-linked lines keep Calc date axes and source-linked formats with equal
  ranges, straight series and no trendlines. Calc can detach the format link when saving
  XLSX and retain the date format and ranges. Automatic clustered worksheet-linked columns
  also keep a source-linked date axis with equal ranges. On qualified single-scale lines and
  clustered columns, major and minor spacing can independently be automatic or fixed in
  positive whole days, months or years.
  A yearly interval keeps its authored unit. On qualified single-scale lines and dual-scale
  columns, either date bound can be fixed to a whole date from March 1900 onward in the
  default calendar. Other fixed date bounds and interval units require loss permission.
  Other category and temporal formats require loss permission, as does replacing an
  incompatible fixed format with linkage. Visible labels sit near the axis or outside either end of the perpendicular scale,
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

Excel notes keep authors, Unicode rich text, repeated attachments, box geometry,
visibility, alignment and shadows. Author names over 65,535 Unicode characters fail in
either policy. Dates, initials, ranges, lists, links and unmapped geometry or effects
require loss permission. With multiple notes on a cell, only the first survives.

- **Outlines and shadows.** Solid black outlines keep positive widths. Other solid
  colors use Excel's default with loss permission, including inherited colors.
  Stroke opacity has its own diagnostic. Disabled outlines leave visibility and
  shadows independent. VML shadows use Cartesian points. Excel rounds shadow
  opacity to a 16-bit fraction. Calc can ignore shadows.
- **Markers.** Styles exclusive to existing notes keep solid black stroke and start marker
  pairs. A zero-width stroke supports a 2.10 mm block or 3.50 mm diamond. A 0.35 mm
  stroke supports a 2.10 mm block. A 0.80 mm stroke supports a 2.40 mm block or
  4.00 mm diamond. Blocks are uncentered and diamonds centered. Shared or default
  declarations, disabled markers, and other geometry or widths require loss permission.
  Excel keeps marker line properties through edits and reopening. PDF print can
  omit marker geometry.
- **Fills.** Solid RGB keeps 0%, 25%, 50%, 75% or 100% opacity. Bound styles can inherit
  RGB from the graphic-family default. Unbound notes use Excel's fill. Disabled
  backgrounds and other opacities use that fill with loss permission.
- **Text layout.** Top, center and bottom alignment survive. With loss permission,
  vertical justification keeps the native setting, positive padding on bound notes
  uses default insets, and fixed height or automatic width keeps saved dimensions.
  Text edits can grow note height.

## Validation and filters

### Validation

Whole, decimal, date, time and text-length rules support six comparisons,
inclusive between and not-between on filled, blank, repeated and covered cells.
Plain messages, prompt-only rules, dropdowns and stop, warning and information
actions survive. Defaults allow blanks and hide prompts and errors. Invalid
saved values and caches can survive.

| Rule | Supported inputs and limits |
| --- | --- |
| Literal bounds | Decimals keep XML spelling. Date bounds start at serial 61 for the 1900 epoch. In qualified 1904 workbooks, comparisons start at serial 0 and complete literal intervals can use a first-day fraction or explicitly signed midnight. Bare zero in an interval can represent an omitted bound in Calc. |
| Literal lists | Used lists get collision-free names and very hidden sheets. They preserve order, duplicates, empty and formula-like text, punctuation and Unicode. Limits are 1,048,576 items and 32,767 UTF-16 units per item. |
| Live bounds | One cell, supported name or scalar expression. Date expressions and rolling times need the default epoch. Date expressions rebase local references in either bound order. Excel can store edited January/February 1900 dates as numbers. Readers differ on errors and name edits. Multi-cell, standalone text and array bounds need loss permission. |
| Custom | Scalar `is-true-formula` treats zero as false and other numbers as true. Errors reject input. Editors coerce text. Expressions handle blanks and blank-only rules with `allowBlank` off. Pinned Calc can reject allowed blanks and some caller-sheet names. |

With the default calendar and automatic A1-compatible calculation, DATE
intervals with two sheet-qualified absolute cells apply the blank policy at
each copied recipient and after reopening. Every mapped DATE interval in the
workbook must use fixed sheet-qualified cells or numeric literals.

Qualified 1904 workbooks keep denied-blank checks on each DATE recipient,
including in groups. All six comparisons accept a sheet-qualified absolute
cell. Single-cell and grouped intervals that fit the 255-character limit keep
blank checks through copies and insertions.

| 1904 DATE interval bounds | Blank policy |
| --- | --- |
| Two sheet-qualified absolute cells, or one such cell and a decimal literal of at least 1, in either order | Either |
| Two decimal literals of at least 1 | Deny |
| A first-day literal with another literal or a sheet-qualified absolute cell, in either order | Either. Calc keeps `+0` and `-0` as explicit midnight. |

With automatic Calc A1-compatible calculation, a sheet-qualified absolute
cell can pair with a fully relative adjacent cell on the recipient's row.
The single cell or single-column group needs a declared base below row 1 and
right of column A. The relative bound follows edits on its authored sheet
and rule copies. If a mixed DATE declaration anywhere in the workbook has
a relative bound on another row, singleton rules use ordinary mapping.
With the same base and calculation requirements, a single-column group that
denies blanks can pair a fully relative same-row bound more than one column
away with a fixed cell on another sheet. Both interval operators order the
live bounds through copies, independent axis insertions and sheet renames.
All six 1904 DATE comparisons can track an explicit same-sheet relative or
mixed bound at the declared singleton base through independent sheet edits.
A singleton `>=` with an explicit relative bound outside this profile needs
loss permission.

In the default 1900 calendar, a single-column DATE group that denies blanks
can use an adjacent or farther fully relative same-row bound with a fixed
cell on another sheet. Both interval operators keep the bounds live through
copies, independent axis insertions and sheet renames. Raw serials, including
0, 59, 60 and 61, stay numeric. Live DATE formulas use the editor's calendar,
and editors can make different decisions for error-valued inputs.

Single-cell date or time comparisons with a fully absolute local bound use
the native allow-blank flag. These relative rules follow copies within and
across sheets and persist after reopening.

- A failing computed date bound such as `DATEVALUE([.B1])` counts as zero when an
  interval disallows blanks and pairs it with a direct fully relative cell, in either order.
- Single-cell time comparisons and intervals with fully relative local bounds qualify,
  including bounds on other rows. An interval can pair a relative bound with a literal
  within native formula limits.
- Grouped time intervals qualify for copy tracking with two fully relative same-row bounds.
- With loss permission and automatic Calc A1-compatible calculation, a
  multi-row TIME group can take two distinct, fully fixed cells from one or two
  other sheets in either supported calendar. The bounds stay live through copies,
  renames and structural edits. Deleted bounds count as zero, and a surviving
  bound remains editable. Physical blanks follow the authored policy. Excel can
  reject error-valued inputs that Calc accepts.
- With loss permission and automatic Calc A1-compatible calculation, a
  single-column, multi-row TIME group that denies blanks can pair a fully
  relative same-row cell with a fixed cell on another sheet in either
  supported calendar. Both interval operators keep the bounds live through
  copies, independent axis insertions and sheet renames. A deleted fixed
  bound counts as zero. Excel can reject error-valued inputs that Calc accepts.

Grouped TIME and default-calendar DATE intervals track row and column insertions
with automatic calculation, two fully relative bounds and the first group cell
on the authored sheet as the base. The 1904 calendar also keeps the same-row,
opposite-side Calc DATE profile with A1-compatible calculation.

| Bound locations and group shape | `between` | `notBetween` |
| --- | --- | --- |
| Above-left and below-right of a multi-row group | Either blank policy | Blanks allowed. Denial also qualifies for Calc in default-calendar A1 mode when the bounds stay outside the recipient rectangle. |
| Above-right and below-left of a multi-row Calc group, with default-calendar A1 calculation and both bounds outside the recipients | Either blank policy | Either blank policy |
| Both above a multi-row group in the caller's column | Blanks allowed. Denial also qualifies for Calc in default-calendar A1 mode. | Blanks disallowed. Allowing blanks also qualifies for Calc in default-calendar A1 mode. |
| Both below a multi-row Calc group in the caller's column, with default-calendar A1 calculation | Either blank policy | Either blank policy |
| Opposite sides of the base column, on its row, in a multi-column group | Blanks allowed. Denial also qualifies for Calc DATE in A1-compatible mode. | TIME in default-calendar Calc A1 mode, with either blank policy and both bound ranges outside the group. |
| Same row and both bounds on the same side of a multi-column TIME group, with Calc A1 calculation and both translated bound ranges disjoint from each other and the group | Either blank policy in the default or 1904 calendar | Either blank policy in the default or 1904 calendar |
| Same row and opposite sides, one column across multiple rows, TIME only | Either blank policy | — |

Calc groups in default-calendar A1 mode accept either reference order. A bound can share the group’s row or column span when both bound ranges stay outside the recipients.
In native 1904 Calc A1 mode, both same-column bounds can be above or below a
multi-row DATE `notBetween` group. Both shifted bound ranges must stay outside
the group. Either reference order and blank policy qualifies.

Tracked group bounds treat blanks and errors as zero, reject numbers against
text bounds and retain fractional DATE days. Editors can differ on text and
errors. Excel can reject error-valued entries that Calc accepts.

With automatic calculation, single-cell DATE and TIME rules can fix one axis
and follow the destination sheet on copy. The relative axis uses the caller's
coordinate. Less-than can fix the row and rejects numbers against text bounds.
Greater-than-or-equal can fix the column and treats `#N/A` bounds as zero.
With the default calendar and A1-compatible calculation, either comparison
can fix either axis. Calc greater-than, equal and not-equal also qualify on
either fixed axis with zero displacement on the relative axis. Greater-than
rejects numbers against text bounds. Equality treats numbers as unequal to
text, including formula-produced empty text. These profiles use zero for
error bounds when the guard fits 255 characters. The original less-than and
greater-than-or-equal guards remain available at that limit. Other mixed
offsets use native references.

A live list uses one area or supported name, including relative, whole-axis and
cross-sheet references. Cells and vectors use inline ranges when they fit.
Unqualified areas follow the caller. Lookup uses caller coordinates on the
base sheet. The base defaults to A1 on the first sheet. An explicit base
must identify an existing cell and sheet. Undefined names and sheets stay
unresolved. Named sources with blanks can bypass Excel membership checks.
Relative sheet displacement and multi-sheet areas require loss permission.

| List source | Binding and copy behavior |
| --- | --- |
| Hidden absolute vectors and cells | Direct absolute vectors accept ODF `none` or Calc `no` with producer metadata. With blanks denied, Calc `no` also covers unshadowed workbook names bound to absolute cells and vectors, including a one-hop workbook alias to a fixed vector on another worksheet. With blanks allowed, a Calc-hidden unshadowed workbook name can bind to a fixed row or column on another worksheet with loss permission. |
| Hidden caller-row or caller-column vectors | With Calc `no` and blanks denied, the caller follows an implicit local span with fixed columns or rows. Fixed-band edits and deletion follow the original sheet. An active shown rule sharing the original column band with a caller-row vector keeps both direct ranges with loss permission. |
| Inline `TRANSPOSE` with producer Calc `no` | One direct absolute vector of at least two cells. With an explicit base and blanks denied, a fixed absolute rectangle on an explicit sheet uses the lossy projection. Showing the list can expose different item order and captions. |
| Rectangles | With automatic calculation, `TOCOL` flattens rows into a hidden column. Numbers display in General. Direct caller-sheet copies need destination coverage. Explicit sources stay fixed. Computed lists can keep the original sheet. |
| Fixed rectangles with loss permission | Tracks insertions in fully absolute rectangles with up to 256 initial cells. Supports direct ranges on explicit sheets, unshadowed workbook and worksheet-local names, unshadowed one-hop workbook aliases and one-hop aliases to direct rectangles within their sheet scope. Identical direct sources share a projection. Copied names follow range edits or alias rebinding. Other recognized fixed bindings are omitted with a diagnostic. |
| Workbook-named vector with fixed sheet and column | Two relative row endpoints follow the validated row on the source or another binding sheet, including copies within it. Name edits and renames stay live. |
| Workbook-named vector with fixed source row | Two relative column endpoints follow copies. Source-row edits stay live in a single-sheet workbook or when one other sheet uses the direct name. Receiving sheets can share it across distinct rules and disjoint bases when each caller's column is either range endpoint. Direct worksheet `SUM` and scalar `INDEX` stay live. Retargeting the name preserves the list when the relative column offsets are retained. Other shared consumers and aliases use ordinary mapping. |

A Calc-hidden named vector that allows blanks keeps the editable workbook name
and follows edits to its foreign source. The projection reserves 16,384 entries.
Excel can reject eligible Booleans, zero, one and entered errors. Growth beyond
the reserve invalidates nonempty entries.

A Calc-hidden direct rectangle can allow blanks when its declared base and
its fixed source are on different worksheets and calculation uses A1-compatible
references. An unshadowed workbook name or a worksheet-local name can bind
directly to the rectangle, or through a one-hop alias in the same scope.
Workbook aliases require both names to be unshadowed. Copies keep the authored
name's scope. True blanks are accepted. Formula-produced empty text qualifies
when the source contains an empty slot. Editors can differ on errors and Boolean
coercion. For a fixed rectangle on another worksheet, two unshadowed workbook
aliases also remain editable when the Calc list is hidden. The list continues
to track the redefined range within the Calc reserve. Excel can differ on
Boolean values, zero, one and stored errors.

A Calc list saved with `table:display-list="no"` that denies blanks can use two
unshadowed workbook aliases leading to one fixed rectangle on another worksheet.
After retargeting to a larger rectangle, newly addressed entries may require
saving and reopening in Calc. Excel can accept physically blank cells and
apply different membership rules to Booleans, zero, one and stored errors.

Excel resizes rectangular spills to the worksheet row limit. When a tracked
rectangle grows beyond 256 cells, Calc rejects nonempty entries and applies
the original blank policy. Insertions can affect other projected Calc lists.

`OFFSET` needs one dimension fixed at one. `INDEX`, `IF` and `CHOOSE` return
cells, vectors or caller-relative rectangles. Names use the rule's sheet
scope. Relative inputs and `INDEX` positions follow the validated cell.
`OFFSET` anchors and one-axis `INDEX` can keep live ranges and aliases. Each
selector list, inline `OFFSET` position or size, and computed projected
`INDEX` position can use one `LET` scope. Inline `LET` with fixed-sheet
relative coordinates needs loss permission. Out-of-grid selections give
`#REF!` for rectangles. Other out-of-grid bindings may require loss permission.

Lossy inline `FILTER` needs automatic calculation and two absolute vectors
of 2–256 cells on one or two sheets, with matching orientation, length and
starting row or column. The fallback can be literal text, a finite signed
decimal or a Boolean (`TRUE()` or `FALSE()`). Empty fallback text requires
blanks to be denied and accepts formula-produced empty text. Nonblank entries
are rejected for zero matches without a fallback, mask errors, unequal edited
lengths, reserve overflow or growth beyond one extra source cell. Named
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

Table, master and page layouts inherit within their declaring part. Absolute same-sheet
unions keep all print cells. Page settings retain paper size, orientation, margins, order,
centering, grid, headings, end comments, first-page numbering and contiguous top and left print titles.
Margins default to zero, or 2 cm in a referenced Calc layout without workbook defaults.
Exact Calc decimal-inch sizes identify A2–A6, ISO B4/B5, JIS B5/B6, C3–C6, C65, DL and
#9–#11 envelopes. Exact standard measurements also identify #9–#12 and #14 envelopes.

| Layout | Supported behavior and limits |
| --- | --- |
| Page breaks | `fo:break-before` and `fo:break-after` inherit, repeat and reset with `auto`. Adjacent declarations share a full-axis break. Grid edges create no empty page. Fitting can suppress breaks. Style edits leave them fixed. Excel and XSD allow 1,024 breaks per axis. The SDK allows 1,022 row and 1,023 column breaks. Column-flow breaks require loss permission. |
| Pagination | Integer scales of 10–400%, independent axis fitting and one-page fitting. With loss permission, a two-page total fits one wide by two tall for a single explicit multirow column on portrait Letter without printed notes, headers or footers. Other page totals use 100%. First-page and fitting counts reach 32,767. Rounded or clamped scales, side-specific layouts, automatic master sequences, separate display or graphics policies and custom dimensions require loss permission. Excel ignores custom dimensions and validators disagree. |
| Headers and footers | Align rich multiline text and retain first/even variants, explicit blanks and ordinary fallback. Empty disabled Calc variants share ordinary stories when neither role needs a variant. Fixed height includes the gap and reserves body margins even for enabled blanks. Scaling adjusts the reserve. Fit-to-page with fixed height requires loss permission. Excel can show lines Calc clips. |
| Fields | Live page number/count, sheet name, file name/path and plain date/time. Calc's generated two-decimal style stays live with canonical date or nanosecond time caches. A fitting generated title snapshots printable ASCII, Latin-1, Extended-A, Extended-B and Latin Extended Additional letters, en and em dashes, curly double quotes and ellipses if it begins with neither `+` nor `-`. Other titles and fixed, adjusted, unrecognized, formatted or explicitly valued fields use caches. Literal and cache fallbacks warn. |
| Length | Each encoded variant allows 255 UTF-16 code units. With loss permission, excess length warns and truncates between commands and Unicode scalars. |

Calc automatic header and footer styles retain superscript (`101% 58%`), subscript
(`-101% 58%`) and baseline reset (`0% 100%`). Other positions require loss permission,
as do Latin font fallback in live names and dates, fractional sizes, automatic color, images,
tables, dynamic sizing or spacing, borders and painted backgrounds. An automatic fallback
reserves the larger of the minimum height and body gap. At 100% without fitting, one ordinary
line with zero minimum and no gap reserves one line at its largest font. Edits can change layout.
Transparent backgrounds and empty image resets are accepted.

Printer defaults accept empty `PrinterName` and `PrinterSetup`, enabled `AllowPrintJobCancel`
and disabled `PrinterPaperFromSetup`. Other values require loss permission.

### Saved views

Views keep selections, scrolling, origin-relative freezes, zoom, preview, and grid, header,
zero, outline and tab flags. Movable panes keep origins, the active pane and positive twip
positions per axis. Page-break preview needs sheet-local zoom. With loss permission, legacy
pixel distances, mixed freezes and splits, and other preview splits use active-pane scrolling.
Zoom defaults to 100%, or 60% in preview, and warns before clamping to 10–400%. Fixed heights
cover rows and empty ranges. Dynamic fitting and conflicting view and print-zero flags need loss
permission.

With loss permission, grouped rows keep cells, formulas, initial visibility and up to seven
outline levels. Group boundaries and collapse controls can differ. Grouped columns keep their
definitions and initial visibility and lose outline controls.

Hidden sheets keep cells and references. A hidden saved tab yields to the next visible tab or
nearest preceding one. With no saved tab, the first visible sheet opens. With loss permission,
an all-hidden workbook unhides and opens its first sheet.

| Setting | Mapping and limits |
| --- | --- |
| Tab colors | Inherit from table styles, including explicit black and the older OpenOffice spelling. Conflicts keep the standard color with loss permission. |
| `ShowPageBreaks` | Sheet guides are independent of views, preview, manual breaks and scaling. Excel pagination queries can initialize them. Calc drops the hide flag on resave. View-scoped flags require loss permission. |
| `GridColor` | Supports 24-bit RGB and automatic `-1` resets, with a shared palette of 64 colors. Visibility, cell RGB and automatic foregrounds are independent. Other alpha colors require loss permission. |

Configuration flags use unique typed Booleans and diagnostics name unmapped keys or registries.
`VisibleAreaLeft/Top/Width/Height` set the embedded window on the first view's sheet.
Twip-rounded widths and cached heights include repeated blanks and hidden dimensions. RTL mirrors
horizontal coordinates from the sheet origin. Missing or zero dimensions use defaults. Partial
cells snap with a warning. Unknown or out-of-space geometry needs loss permission. Out-of-bounds
rectangles fail.

### Workbook settings

Explicit Excel A1 string references and scalar worksheet `INDIRECT` stay active. Other explicit
modes require loss permission. Calc retains its combined A1 and Excel R1C1 modes. Combined A1
accepts both sheet separators, and other editors can reject dots in reference text. Excel R1C1
mode uses explicit R1C1 arguments in scalar `INDIRECT` and generated reference formulas.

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
