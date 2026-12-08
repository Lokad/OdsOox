# Spreadsheet conversion: ODS → XLSX

See the [usage example](../README.md#use-the-library) and
[stream and memory contract](memory.md) for `SpreadsheetConverter.ConvertAsync`.

[Values](#packages-and-values) · [Formats](#calendar-and-number-formats) ·
[Styles](#styles-and-geometry) · [Formulas](#formulas-and-names) · [Charts](#charts) ·
[Validation and filters](#validation-and-filters) · [Printing and views](#printing-and-views)

## Packages and values

ODF 1.2–1.4 input requires single-disk ZIP32, UTF-8 part names and stored or
deflate compression. The first entry is the stored mimetype, with no local extra
field and a matching manifest entry. The reader checks package identities, paths,
headers, manifest references and consumed CRCs. Encryption, ZIP64, DTDs and external
entities fail. Nonempty script and event registries need loss permission.

Output is Transitional SpreadsheetML with fixed ZIP timestamps and entry order.
It allows 65,534 parts below the ZIP64 size and offset limits. Sheet names must
be representable and unique without regard to case.

| Source | Mapping |
| --- | --- |
| Blanks and strings | Distinct blanks and explicit empty strings. Unicode inline strings keep leading `=` and literal OOXML escapes as text. |
| Finite numbers and Booleans | Trimmed numeric spelling without a double round trip. Native Booleans, including false. |
| Dates and clocks | Native 1900 or qualified 1904 numbers. Fixed nonnegative durations use numeric days and elapsed formats, including over 24 hours. |
| Percentages and currencies | Original numbers, supported formats and three-letter uppercase currency codes. |
| Repeats and sparse blanks | Compact records and coordinate advances without expanding blank ranges. Repeat arithmetic is checked before expansion. Column declarations can be omitted. |
| Merges | Rectangles and covered-cell scalars. Overlap or missing coverage fails. |
| Hidden dimensions | Hidden rows and columns, including blank rows and compact ranges. |

Limits are 1,048,576 rows, 16,384 columns and 32,767 UTF-16 units per cell or
note. Unknown scalar types and unmapped temporal domains fail under both policies.

ODF 1.4 errors (`office:value-type="error"` and nonempty `office:string-value`)
and legacy Calc caches support `#DIV/0!`, `#NAME?`, `#N/A`, `#NULL!`,
`#NUM!`, `#REF!` and `#VALUE!`. Ordinary strings stay text. `office:error`,
unknown codes and display-only errors fail. Unsupported captions or rich error
formatting require loss permission.

Raw paragraph tabs, CR and LF collapse to spaces and trim across spans.
Explicit spaces, tabs, line breaks, NBSP and scalar whitespace survive. Without
`office:string-value`, a space-only paragraph in multiline text or one trailing
ASCII space needs loss permission. Paragraph breaks, hard breaks and scalar LF
enable wrapping. Conflicting no-wrap needs permission. Fixed row heights can clip.

### Calendar and number formats

#### Date systems

| Epoch | Mapping |
| --- | --- |
| 1900 | January 1 maps to 1, February 28 to 59 and March 1 to 61. February 29 has no mapping. Before March, Excel can show the previous weekday and Calc the previous day. Calendar-formatted numbers start on March 1. Earlier typed dates fail with numeric or elapsed formats, formulas or used value-validation predicates. Prompt-only controls and unused rules are exempt. |
| 1904 | Native in chart-free workbooks with a January 1, 1904 epoch, typed dates from that day and calendar-formatted numbers from serial 1. Stored numbers stay unchanged. Other 1904 workbooks or epochs use 1900 with loss permission. |

Years 1900–9999, unzoned clocks and XML `24:00:00` use 100 ns resolution.
Rounding into another day, zoned or earlier dates, negative durations and
calendar month or year durations fail. Fixed durations must stay below
2,958,466 days.

Calendar algorithms, dependent matching formulas, displayed precision,
partial-cell matching and iteration require loss permission. See
[saved results](#defined-names-and-saved-results) for calculation mode.

Typed date, time, percentage and currency cells preserve source type, value
and unit in `extLst/ext` with URI `urn:lokad:odsoox:source-scalar:1`. Its
`scalar` element in `urn:lokad:odsoox:source-data:1` stores ODF `office:*`
attributes with canonical calendar or ISO-duration spelling. Native display
and calculation use floating-point precision.

#### Number pictures

Explicit pictures resolve in the declaring part with common named fallback,
inheritance and defaults. Typed fallbacks use ISO dates and clocks, elapsed
hours with milliseconds, and two decimals for percentages and amounts with
literal currency codes. Omitted decimal precision uses native General and
can display differently.

| Field or profile | Support and limits |
| --- | --- |
| Native fields | Padding, grouping, optional decimals, scientific notation, quoted literals, Gregorian fields and localized names, clocks, elapsed fields, AM/PM, percentage scaling and text placeholders. One UTF-16 spacing `number:fill-character` works with an explicit worksheet field. Chart, extra and General fills require loss permission. |
| Scaling | Powers of 1,000 through divisor exponent 128 plus decimal slots and two more for percentages. Engineering intervals 2–30 preserve mantissa padding, including zero. Other factors, grouped padding wider than the interval and overlength zero sections require loss permission. |
| Embedded text | Explicit ungrouped decimals accept `number:embedded-text` at positions 1–30 from the right, or before shorter numbers. One space aligns optional digits. Other active replacements require loss permission, including an empty replacement with only optional digits because Excel shows a decimal point on whole values. |
| English signs and zero | Fixed-precision en-US and en-GB numbers and percentages, plus en-US USD, keep optionally red parentheses and matching `value()>=0`. Decimal and percentage pairs with matching locale tags and volatile sign branches can add literal exact-zero text and an optional fixed-precision field. A percent zero field needs percentage sign sections. US decimal signs accept a literal dollar prefix. |
| Signed percentages | Named en-US and en-GB pictures with two matching decimal places keep positive plus, red minus and an exact-zero en dash. The en-US red-minus picture also accepts numeric zero, and its dash picture also accepts red parentheses. |
| European decimal signs | With loss permission, matching fixed-precision number and percentage pairs in de-DE, es-ES, fr-FR, it-IT and nl-NL keep red parentheses. French ungrouped two-decimal percentages can show an exact-zero en dash and one ordinary space before `%` in both sign sections. Named ungrouped French cents can use an exact-zero hyphen. Excel uses its configured separator. |
| Units | Named Thai ` กก.` keeps two decimals, optional grouping, red parentheses and Thai digits or an exact-zero en dash. Grouped pictures with one required whole digit can add optional digits after the required fractional digit. Decimal pairs can share a space and ASCII letters, optionally preceded by a degree sign. German two-decimal pairs keep grouped ` m²` and ungrouped ` m³`. |
| Paint and text | Qualified en-US and en-GB number and percent sections keep black, blue, cyan, green, magenta, red, white or yellow independently of the font. Palette and percent zero pictures require loss permission in differential formats. A fourth section accepts one text placeholder with literal affixes. Calc can omit affixes on formula text and typed numeric-looking strings. Named ungrouped French two-decimal pictures can combine a text prefix with red parentheses and an exact-zero hyphen, with loss permission for separators and text display. |

Named red-parenthesis pairs require equal explicit symbols. US and British cents
can reserve the closing width in the nonnegative section. Named grouped British
cents also reserve it at exact zero alongside a bare en dash.

Named ungrouped fr-CA and pl-PL pairs keep a spaced suffix and plain or red leading
minus. Named ungrouped es-AR pairs keep a tight dollar prefix and plain or red
parentheses. Both sign sections need explicit locale symbols and matching whole
amounts or cents. Zero uses the nonnegative picture. Cents need permission for
editor decimal separators.

| Locale | Currency and section rules |
| --- | --- |
| en-GB, en-IE | Leading £ on ungrouped whole pounds or grouped or ungrouped cents. Leading € on Irish grouped or ungrouped cents. |
| en-AU | Tight `$` prefix, plain or red leading minus, whole amounts or cents. Matching precision, grouping, explicit symbols and scope. Nonnegative section at zero. Grouping or cents need loss permission for editor separators. |
| en-CA, en-NZ, en-HK, en-JM, en-TT | Automatic worksheet styles keep a tight explicit local dollar prefix on grouped whole amounts or cents with an ordinary or red leading minus. Sign sections need matching grouping, precision, locale and scope. Zero uses the nonnegative picture. Editor separators require loss permission. |
| ar-AE AED, ar-EG EGP, ar-MA MAD | Automatic worksheet styles keep the explicit right-to-left-marked currency prefix, an ordinary space, and an ordinary or red trailing space and minus on grouped whole amounts or cents. Both sections require the same currency selector and precision. Zero uses the nonnegative picture. Loss permission covers editor separator variation. Saving and reopening the XLSX in Calc with Arabic separators can misplace grouping or change displayed precision. |
| en-CA, es-MX | Leading local dollar or peso sign on grouped or ungrouped cents. Named en-CA worksheet pairs also support matching grouped or ungrouped whole amounts or cents, red parentheses, and numeric zero or a dollar sign plus en dash. Cent pictures can reserve the closing width for positive and exact-zero sections. |
| fr-CA | Automatic worksheet styles keep grouped whole dollars or cents with an ordinary space before the dollar suffix and a plain or red leading minus. Both sign sections require matching precision and grouping with explicit fr-CA symbols. Zero uses the nonnegative picture. Editor separators require loss permission. Named worksheet pairs use a space before trailing `$` and red parentheses. Matching ungrouped whole pictures use numeric zero or an en dash before `$`. Matching ungrouped cents use a bare en dash and require loss permission for Excel separators. |
| de-CH | `CHF` plus one space and cents. Grouping requires loss permission for editor separators. Named red-parenthesis accounting pictures can group independently and show `CHF –` at exact zero, with loss permission for editor separators. |
| de-DE, de-AT | One space before trailing €. German grouped or ungrouped cents require loss permission for editor separators. Named Austrian worksheet pairs keep red parentheses and numeric zero or an en dash before €. Excel and Calc can use their configured separators. |
| nl-NL | Named two-decimal euros with leading € and one ordinary space, an ordinary or red trailing minus for negatives, and the nonnegative picture at zero. Sign sections use matching grouping and explicit nl-NL euro symbols. Requires loss permission for editor separators. |
| cs-CZ | Spaced Kč suffix and plain or red leading minus, whole amounts or cents. Matching precision, grouping, explicit symbols and scope. Nonnegative section at zero. Grouping or cents need loss permission for editor separators. |
| en-ZA | Grouped whole amounts and cents in automatic worksheet styles. The positive picture has a space after the rand symbol, and the negative picture uses a tight R- with ordinary or red paint. Loss permission for editor separators. |
| pl-PL | Automatic worksheet styles keep grouped whole amounts or cents with an ordinary space before zł and a plain or red leading minus. Named grouped or ungrouped cents keep the spaced suffix, red parentheses and numeric zero or an en dash before zł. Loss permission applies to editor separators. |
| da-DK | Named grouped or ungrouped cents with `kr.` plus one space, red parentheses and `kr. –` at exact zero. Loss permission for editor separators. |
| nb-NO | Named cents with `kr` plus one space, red leading minus and `kr –` at exact zero. Matching grouping and loss permission for editor separators. |
| pt-BR, sv-SE | Grouped or ungrouped cents with loss permission for editor separators. Brazilian pictures use leading `R$` with matching ordinary or no-break space. Swedish pictures use trailing `kr` with red parentheses and can group each sign independently. Both allow an en dash or the nonnegative picture at zero. |
| es-AR | Grouped whole pesos or cents with an immediate `$` and ordinary or red parentheses on negatives. Automatic worksheet styles require explicit es-AR symbols, matching precision and grouping, and the same scope. Zero uses the nonnegative picture. Loss permission for editor separators. |
| es-CL, id-ID | Whole amounts, matching grouping and explicit CLP or IDR in the same scope. Chilean `$` is immediate with a space and minus after it on red negatives. Indonesian `Rp` is immediate with ordinary or red parentheses. Zero uses the nonnegative picture. Grouping requires loss permission for editor separators. |
| tr-TR, ru-RU, ms-MY | Leading minus with tight `₺` (red only), spaced `₽` suffix or tight `RM` (plain or red). Whole amounts or cents with matching precision, grouping, explicit symbols and scope. Nonnegative section at zero. Grouping or cents need loss permission for editor separators. |
| vi-VN | Named ungrouped whole amounts with red parentheses and trailing `₫`, tight or separated by an ordinary or no-break space. Exact zero can use the matching number or an en dash with a spaced suffix. Grouped whole amounts with one ordinary space and matching numeric zero require loss permission for editor separators. |
| ja-JP, fr-FR | Grouped or ungrouped whole yen with leading ￥ (U+FFE5) and Western digits, or ungrouped whole euros with a space before €. Both allow an exact-zero en dash. Ungrouped euro cents also keep matching red parentheses and the spaced suffix with loss permission for Excel separators. Differential formats require loss permission. |
| ja-JP leading minus | Whole amounts with immediate ￥ (U+FFE5) and ordinary or red leading minus. Matching grouping, explicit ja-JP symbols and the same scope. Zero uses the nonnegative picture. Grouping requires loss permission for editor separators. |
| zh-CN | Grouped whole amounts or cents with an immediate fullwidth ￥ (U+FFE5) and an ordinary or red leading minus. Automatic worksheet styles require matching sign sections and explicit zh-CN symbols. Zero uses the nonnegative picture. Loss permission for editor separators. Calc zh-CN can substitute the font when resaving the column-default style. |
| he-IL | Whole or two-decimal shekels with an explicit left-to-right mark (U+200E) immediately before ₪, one ordinary space after the sign and a minus after the space on negatives. Ordinary and red negatives use matching precision and grouping and the same style scope. Zero uses the nonnegative picture. Grouping and cents require loss permission for editor separators. |
| ko-KR | Named whole amounts with leading fullwidth won (U+FFE6) or narrow won (U+20A9), red parentheses and an exact-zero en dash. The symbol is tight, spaced with an ordinary space for ungrouped amounts, or spaced with NBSP for grouped amounts. Tight ungrouped pictures allow numeric zero. Excel uses its configured grouping separator. Matching Calc narrow-won currency identifiers keep the glyph and record `KRW` in the source-value extension. Differential formats require loss permission. |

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
| ja-JP | Explicit `gengou` supports short and long era names, padded era years and mixed Gregorian years. Short fullwidth digits cover HH:MM:SS with optional milliseconds and Gregorian YYYY-MM-DD, YYYY年MM月DD日 and YYYY年M月D日. They also cover a long era name with year/MM/DD or year年MM月DD日 when all date fields use `gengou`. Gregorian weekday pictures include unpadded dates with a short weekday in fullwidth parentheses, padded dates with a long weekday in fullwidth parentheses, and YYYY-MM-DD followed by a space and a short weekday. Padded `gengou` dates also support short or long weekdays in fullwidth parentheses when every field uses that calendar. |
| zh-TW | Explicit `ROC` supports Minguo years, era names and mixed Gregorian years. Minguo year or era fields before 1912 require loss permission. Short fullwidth digits cover Gregorian YYYY-MM-DD and worksheet YYYY年M月D日 with independent month and day padding when every date field is explicitly Gregorian. Clock pictures cover HH:MM:SS with optional milliseconds, and AM/PM HH:MM:SS with optional milliseconds. Padded fullwidth elapsed [HH]:MM:SS stays editable with loss permission because Excel can use Chinese numeral-unit characters in elapsed hours, such as ２十３ for ２３. Excel configured for en-US displayed Gregorian years in the tested ROC era-year picture. |
| Thai | Gregorian or Buddhist fields with Western or Thai digits. Mixed years require diagnosed Gregorian fallback. Qualified leading Buddhist era names use literal captions alongside editable dates and clocks. Short Thai transliteration covers worksheet HH:MM:SS clocks with optional milliseconds and an optional AM/PM marker before or after the padded clock, elapsed [HH]:MM:SS and [MM]:SS with optional milliseconds, elapsed [SS].000, whole numbers with optional standard grouping, decimals, percentages, mixed `# ??/??` fractions and amounts with an explicit baht prefix. A split script font on an integer uses the Western face with a diagnostic. Calc can drop the separate Thai locale tag after a baht format changes to Western digits. |
| fa-IR | Persian dates require `persian` on all calendar fields. Mixed calendars require loss permission. Short Persian transliteration applies to dates and numbers. Calc shows Gregorian dates and Western digits in scientific notation. |
| Arabic and Hebrew | Gregorian dates. Saudi Arabic Hijri weekday fields with Western digits keep their names alone or beside Gregorian date fields. Short Arabic-Indic transliteration applies to Arabic Gregorian dates and numbers. |
| hi-IN, mr-IN, ne-NP, bn-IN, bn-BD | Short Devanagari or Bengali digits for two-decimal numbers and percentages, HH:MM:SS clocks with optional milliseconds, and YYYY-MM-DD with all fields explicitly Gregorian. |
| hi-IN, bn-BD | Padded 12-hour HH:MM uses short native numerals with loss permission because Calc and Excel use different AM/PM labels. hi-IN accepts the marker before or after the clock. bn-BD accepts it after the clock. |
| hi-IN, bn-IN, bn-BD, gu-IN | Short native numerals for worksheet elapsed time. hi-IN, bn-BD and gu-IN support [HH]:MM:SS. hi-IN and bn-IN support [HH]:MM:SS.000. bn-BD supports [MM]:SS.000. |
| hi-IN, mr-IN, bn-IN, bn-BD | Ungrouped two-decimal ₹ in the Indian locales and ৳ in bn-BD keep an immediate prefix, a prefix with one space, or a suffix with one space. |
| bn-BD | Two-decimal numbers and percentages support three-digit grouping. Matching grouped two- and three-decimal sign sections keep red parenthesized negatives and an en dash or localized digits at exact zero. Grouped taka cents keep an immediate ৳ prefix or a one-space suffix. Matching two-decimal sign sections retain red parenthesized negatives and an en dash at exact zero for grouped prefix, grouped suffix and ungrouped prefix pictures. The grouped prefix can also display numeric zero. |
| hi-IN, bn-IN | Matching ungrouped whole-rupee or two-decimal sections retain red parenthesized negatives and an en dash at exact zero for an immediate ₹ prefix or a one-space suffix. The prefix can also display numeric zero. |
| gu-IN | Short Gujarati transliteration in ungrouped two-decimal numbers and percentages, HH:MM:SS.000 clocks and YYYY-MM-DD with all fields explicitly Gregorian. Indian lakh/crore grouping requires diagnosed fallback. Worksheet D MMMM YYYY and named D MMM YYYY require explicit Gregorian fields and loss permission for editor differences in month names and abbreviations. |
| hi-IN, bn-IN, gu-IN, bn-BD | Day-first Gregorian dates with short native numerals. hi-IN and bn-IN use padded DD/MM/YYYY, and gu-IN and bn-BD use unpadded D/M/YYYY. Worksheet Hindi D MMMM YYYY with explicit Gregorian fields requires loss permission for month-name spelling differences. |
| my-MM | Date, currency and number pictures support short Burmese transliteration. Explicit digits also cover padded worksheet HH:MM and elapsed [HH]:MM, with optional seconds and milliseconds. Padded wrapped clocks support trailing Burmese AM/PM. Omitted transliteration uses Western digits. Calc can change digits or currency or fraction display on import. |

Short Thai and Burmese transliteration keeps padded, wrapping `HH:MM:SS.00 AM/PM`
editable with loss permission. Excel and Calc can round hundredth-second displays
differently.

Other calendars and numeral systems require diagnosed fallback. Excel
uses configured separators and can save placeholders for fallback locales.
Calc can drop named tags on save or import sw-KE, az-Cyrl-AZ, bs-Cyrl-BA,
es-419, es-CU, es-US, fr-029, fr-CD, fr-CM, fr-HT, fr-MA, fr-RE, hr-BA,
ru-MD and both Serbian scripts in BA using its profile locale. Localized
names and AM/PM vary by editor and region.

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
| ar-SA worksheets with loss permission | Named Arabic-Indic `# ??/??` pictures keep red parenthesized negatives with matching widths or one digit each for the negative numerator and denominator. Excel can show Western zero or change fraction alignment or rounding. |
| en-US, nl-NL worksheets | Cap 99 for nonnegative values and 999 for red negatives. Loss permission in differential formats. |
| Fully zero-filled numerators | Two or three digits in mixed and improper en-US, en-GB and fr-FR, or grouped en-US and en-GB. Matching ` ft` in two-digit grouped English or ungrouped mixed British and French pictures. |
| Worksheet pairs with loss permission | Red parentheses in it-IT improper `??/??` and de-DE grouped `#,##0 ??/??` capped at 99. Named en-US pairs use fixed sixteenths for nonnegative values and red thirty-seconds for negatives. Matching named en-US mixed sixteenths can require two zero-filled numerator positions. Excel can change zero padding and midpoint rounding. |
| Named grouped variable worksheet pairs with loss permission | Caps 99 and 999 with red negatives. In de-DE and fr-FR, optional or zero-filled numerators can share ` ft` or ` m`. In en-GB the shared suffix is ` m`, plus ` ft` with three zero-filled digits. In es-ES, it-IT and nl-NL, optional numerators can share ` m`. |
| Named grouped fixed worksheet pairs with loss permission | In de-DE, en-GB, es-ES, fr-FR, it-IT and nl-NL, `#,##0 ?/16`, `#,##0 ??/32` and `#,##0 ??/64` keep red negatives and optional matching ` ft` or ` m`. The same profile covers `#,##0 ?/8`, with a matching feet or metre suffix required for the British red-section profile. `#,##0 ?/4` also keeps matching sections in de-DE without a suffix and in en-GB with an optional matching ` ft` or ` m` suffix. |

Named en-GB `# ?/4` and pt-BR `# ?/16` keep matching red-parenthesis
negatives with loss permission. Excel can change blank-fraction padding
and, for Brazilian sixteenths, midpoint rounding. Excel midpoint behavior for ungrouped British quarters is unverified.

Ungrouped en-US worksheets keep two blank whole slots, alone or with
matching sign sections. Fixed sixteenths accept two optional numerator
slots. Red negatives in `?? ??/??` and `?? ???/???` and blank-whole
differential pairs need loss permission for near-zero rounding. A Calc
maximum numerator width equal to its explicit minimum is redundant for
fixed fractions.

Extended zero-filled numerators require explicit minima and worksheet
caps 99 or 999, with optional leading slots for wider maxima up to 30.
Other zero-filled denominators, grouped sign pictures and suffixes require
loss permission, including en-US `# ??/00` capped at 99.

| Lossy fallback | Result |
| --- | --- |
| Explicit maximum through eight digits | Widen to same-width all-nine if needed. One warning covers widening, excess denominator clipping or both. |
| Omitted maximum, explicit numerator minimum 0–30 and denominator minimum 0–8 | Report a finite maximum from 9 to 99,999,999. Zero denominator minimum keeps one optional slot. |
| Other unsupported maxima or padding | General or, for fixed denominators, omit excess padding. |

Rounding preserves values, caches and units. Blank padding can differ in grouped
fixed pictures. Midpoints can differ for either sign of en-US fixed pictures and
for grouped fixed pictures. At `±0.0625`, Excel shows signed British grouped
eighths with the unit, and Calc shows zero. Capped Italian improper and grouped
German/French optional pictures can round small values to zero. Grouped Spanish,
Italian and Dutch variable pairs can also differ near zero. Excel normalizes
entered negative zero and can trim one zero from rounded-zero mixed numerators.

Excel hides the fraction in `# ??/00`. Calc shows `0/01`. At `±0.0625` with a
one-digit denominator, Excel hides the mixed fraction and shows improper `0/1`.
Calc shows `±1/9`. Excel can suppress `±1/99999999`, but with sufficient width
keeps 8–30 all-nine digits with zero or full denominator padding. Calc uses
General at 9–18 digits and at 19–30 in XLSX, and one-digit fractions at 19–30 in ODS.
Other editors can ignore large maxima or style scope.

## Styles and geometry

Styles resolve in their declaring part and family, in cell, parent, row, column and family-default
order. Omission continues lookup. `normal` and `none` reset properties. Cycles and missing
references fail. Flattening keeps gallery names and nondefault styled blanks. An applied nondefault
named style inheriting Western weight from another nondefault named style needs loss permission.
Its weight survives, and ancestor edits stop propagating. Named Calc row defaults supply Western
face, size, weight and posture ahead of column defaults. An explicit cell with a named owner uses
its own style or the cell-family default instead. It keeps its weight and posture when a column default
supplies bold or italic. Cells based on the column's named style can inherit from it.
Unstyled cells follow edits to a complete named row font when they use its whole native font.
Partial row fonts and direct cell font overrides retain resolved formatting.

A General number can follow a directly applied named Calc style based on empty Default that
sets Western face, size, weight and posture. The whole cell font must match, without a competing
row default or directly authored Asian or complex-script properties. With loss permission,
this also works with the style's en-US `0.00` or `#,##0.00` picture. Excel follows edits to the
named picture after reopening, while Calc keeps the saved cell picture. A direct automatic child
can also keep the complete Western font live beside local opaque fill, fixed centered alignment
or a colored thin top border, alone or combined. An automatic child of an owner that sets only a
complete Western font can instead hold
either picture with optional opaque fill, fixed centered alignment and a colored thin top border
with the other edges cleared. Local picture, fill, alignment and border edits stay independent of
the named font. With loss permission, literal numbers can follow a complete Western-only owner
that defines an opaque fill and a supported en-US two-decimal picture. A direct automatic child
may retain a distinct opaque fill, a different supported two-decimal picture or both. An owner
with an equal or clear local fill, an equal picture or a named descendant stays outside this
scope. Excel keeps later named fill and picture edits. Calc materializes them on XLSX resave.
Later edits that make a named fill or picture match a local override are outside the qualified scope.
The same local properties can accompany an eligible three-script owner with loss permission.
Western font edits stay live. The Asian and complex-script fonts cannot follow independent named
edits in XLSX.

A complete Western-only owner can instead pair its fixed decimal picture with a colored thin
top border and cleared side and bottom edges. A direct automatic child can hold a distinct thin
top color with the other edges cleared, a different supported decimal picture, or both. Named
thin top color edits stay live after resaving. Calc keeps the saved picture after XLSX resave.
Equal local borders, explicit local clears and edits that make the named color match a local
override are outside this scope, as are changes to the line class, width or other edges.

A typed civil date can keep an independent local en-US `yyyy-mm-dd` picture and the same optional
fill, alignment and top border while following edits to a complete Western-only named font.
This scope covers literal dates with a local picture. Date-time values, formula results and
dates with inherited pictures keep resolved formatting.

With loss permission, a directly applied named style declaring face, size, weight and posture in
all three scripts keeps Western font edits live on General numbers. Asian and complex edits do
not follow the owner independently. With loss permission, a directly applied Western face-and-weight
owner also stays editable on General numbers, with size and posture fixed at the values inherited
from empty Default.
A General number can derive directly from either eligible font-only owner and keep independent
opaque fill, fixed centered alignment, both, or a colored thin top border with other edges cleared.
A complete Western-only owner also allows the border to combine with either or both settings.
A formula with a saved numeric result can follow that same complete Western-only owner
with General or an independent local en-US `0.00` or `#,##0.00` picture. Local fill, fixed centered
alignment and a thin colored top border with the other edges cleared can also stay independent.
The formula must add, subtract, multiply or divide two local cell references, or one local
reference and a numeric literal. Other formula
shapes, direct font overrides and cells with row styles keep resolved formatting.

Roman, swiss, modern, script and decorative hints share matching face names within scope. Direct
hints need a face on the same element. A face change clears its classification. Loss permission
covers conflicting hints (the alias wins), system-family selection, active pitch, unbound faces,
secondary names, quoted internal commas, conditional family changes and header/footer hints.
Explicit and inherited names survive. A named Calc reset can use the workbook default. Unused faces
may omit a family. An empty content-local declaration may omit the pitch warning when its aliases
are unused and drawing scope is known.

An empty named Calc `Default` can use XLSX's `Normal` font and keep local overrides and the
separate East Asian face. A Normal edit can update Western runs in mixed-script cells in Excel.
Calc can leave those runs unchanged.

| Property group | Supported values and bounds |
| --- | --- |
| Fonts and rich spans | Latin, East Asian and complex profiles with family or alias, 1–409 pt absolute size, bold and italic. Shared underline, strike and RGB or automatic color. Family names allow 31 UTF-16 units. |
| Cell formatting | Solid RGB or transparent fill, outer and diagonal borders, left/center/right/justify, top/middle/bottom, wrapping, shrinking and rotations of 0–90° or 270–359°. |
| Borders | Solid, dotted, dashed and double at native thin, medium and thick widths. Zero removes the line. |
| Style tables | Named styles allow 255 UTF-16 units. A workbook can have up to 65,490 cell formats. |
| Lengths | pt, pc, in, cm and mm. Row heights reach 409 pt. Column widths reach 255 units of the default font. |

Border shorthands need width, style and RGB. Solid outer borders in [0.255, 0.275) mm map to thin.
Other profiles allow 0.01 pt around 0.75, 1.5 and 2.25 pt. Wider quantization, independent
double-line widths, padding, language and unmapped properties need loss permission.
`style:diagonal-bl-tr` and `style:diagonal-tl-br` inherit and reset separately. Conflicts keep the
top-left to bottom-right line with loss permission.

`style:text-align-source="fix"` uses paragraph alignment or left. `value-type` aligns strings left
and other fixed scalars right, including Booleans and errors. The selector and paragraph alignment
inherit separately. Omission uses paragraph or General alignment. Type-dependent formulas use
General with loss permission, which conditional selectors and rich numeric or Boolean displays also
need. Typed caches survive. Edits lose dormant alignment.

Nested spans inherit and reset against the cell font. Underline type and style inherit separately.
Width `auto` and color `font-color` use native size and text color. Separate cell underline paint
and thickness need loss permission.

Script profiles inherit separately and default to Latin. Literal cells, notes and print text use
ODF script classes and scoped aliases. Weak characters follow the preceding script. Tabs, breaks
and unknown recalculated types or values use Latin. Runs retain current fonts. Edits can lose
dormant script choices. With loss permission, names survive and font sources and embedded fonts are
omitted unopened. Fixed literal pictures may use one font. Formula results and pictures needing
multiple script fonts, relative sizes or script overrides need loss permission.

`style:use-window-font-color` selects automatic color independently of RGB. Full opacity and Calc's
zero marker with explicit automatic color produce opaque text. Other opacity values need loss
permission. RGB still inherits. Explicit false restores inherited RGB or black. Flattened cell,
run, note and conditional styles lose dormant RGB on edits. System settings govern automatic color.
Dark-background printing remains unqualified.

Rows keep saved heights, including optimal heights, or 15 pt for uncached explicit defaults. Fixed
repeats keep separate rows. Explicitly styled blanks keep their style through row and column
default edits.

Fixed columns use 1/256-character units and 96-DPI maximum digit widths for regular Arial 10/12,
Aptos 11, Calibri 11, Times New Roman 11 and Verdana 10. Other fonts use Arial 10 metrics with a
warning. Visible styled columns with implicit widths use the 96-DPI native estimate. Named styles
keep declared widths. Excel applies the sheet default to inherited columns even after unhiding.
Calc can use its application default. DPI and font substitution affect display. Automatic and
relative sizing use Arial 10, General, with loss permission.

Table `style:writing-mode` resolves horizontal layout across defaults, parents and resets. It
accepts `lr-tb`/`lr`, `rl-tb`/`rl` and `page` for page direction. Omission keeps the table default.
Saved views use the resolved direction. Cell addresses, formulas, values, merges and text reading
order stay independent. Vertical and sideways modes need loss permission.

### Protection

Unencrypted XLSX keeps edit locks and formula visibility across
inheritance, resets, row/column defaults, blanks and qualified conditional
styles. The fixed style applies when no condition matches. Results stay
visible.

`loext:table-protection` preserves locked/unlocked selection and permissions
for row/column insertion or deletion, filters and pivots. It accepts XML
whitespace around `true`/`false`, historical `table`/`officeooo` names
and selection aliases. Omitted options deny. Without the element,
protected sheets allow selection. Options are dormant when unprotected.
Pivot permissions are independent of pivot support.

Two-byte base64 keys with `table:protection-key-digest-algorithm` set to
`http://docs.oasis-open.org/office/ns/table/legacy-hash-excel` copy to
the XLSX verifier without password recovery, including zero and unprotected
sheets. Default SHA-1, second digests and other incompatible keys need
loss permission to drop the password.

`table:protected="false"` keeps style protection. True omits the independent
lock with loss permission. Malformed flags fail. Whole-cell hiding requires
loss permission, keeps lock and formula hiding, and leaves content visible.
A hidden number format would also hide content after unprotection.

### Conditional styles

Ordered table-cell maps retain six numeric comparisons and between/not-between
with literal XML decimals, preserving spelling/order. Targets use common
named cell styles with inherited properties and declaring-part pictures.
Differential formats keep font resets, RGB or automatic text color, RGB
fill, compatible borders, non-temporal pictures and protection. Omitted
values use the combined cell, row and column base.

Incompatible script effects fall back to Latin with loss permission,
which face/size, alignment, thick/double outer borders and temporal
pictures also need. Supported effects and the full predicate survive.
Cell maps mask row then column maps even without a match. Sparse and
blank bindings stay compact and valueless. Conditional diagonals resolve
paint and direction against the saved base and stay fixed after base edits.
Calc renders qualified rules. Excel PDF export can differ from
`DisplayFormat`.

Unsupported predicates omit the ordered map with warnings. Fixed style
and data survive. Examples include string/formula predicates, nested
targets, other families, data bars, color scales and icon sets. Editor
style assignment leaves ODF map bindings fixed.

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

Default-calendar scalar comparisons accept cells, literals, arithmetic,
concatenation and single-sheet `INDEX`. `IF`, `CHOOSE`, `IFERROR` and `IFNA`
select these operands or blanks. Logicals compare as 0/1. Calc near-equality
distinguishes representable integers. Text equality is case-sensitive unless
explicitly disabled. An explicit true flag needs loss permission for ordered
text and other equality profiles. Locale determines order. A right-hand cell
error wins when both cells have errors. Otherwise evaluation order applies.

Single-cell arrays share comparisons across logic and same-type `IF` arms.
Mixed arms can share one repeated pair. Long logic shares `INDEX` positions
across supported lazy branches and handlers. Scalar logic and rounding can use
one conditional text scope. `AND` and `OR` preserve eager errors and native ranges.

| Branch | Behavior |
| --- | --- |
| `IF` | A lone condition returns a logical, omitted third returns `FALSE` and explicit empty arm gives numeric zero. Calc keeps the outer conditional and mixed types for cell comparisons with a numeric literal of magnitude ≥`1E-280` and one generated scope. |
| `CHOOSE`, `IFNA` | Native Boolean/text results for `CHOOSE`. Two scalars for `IFNA`, with fallback on `#N/A`. |
| `COM.MICROSOFT.IFS` | Up to 127 ordered scalar pairs, omitted conditions false. With literal/supported error results, one direct-cell condition or up to two plus `TRUE()` use text coercion. Empty/unknown text gives `#VALUE!`. Two supported cell/number equalities then `TRUE()` share bindings with scalar literals/errors, evaluating the second equality only if the first is false. |
| `COM.MICROSOFT.SWITCH` | Up to 126 scalar pairs and a default. Whole-cell calls on a direct-cell selector with numeric literal keys can use locale-dependent spelling. Blanks fall through, logicals match 0/1 and number/error behavior survives. Locale-specific numeric spelling covers Calc en-US/cs-CZ and Excel with a decimal point. |

Other `IFS` and `SWITCH` cases use editor coercion. Unmapped omissions and
unreduced ranges need loss permission. Composed `SWITCH` applies spelling once,
preferring direct calls, then unchanged three-argument scalar `IF` result arms,
then complete scalar `POWER` operands. Ambiguous or rewritten sites and oversized
keys use native coercion.

With the default calendar, worksheet `INDEX`, `ABS` and scalar arithmetic
keep live selectors over one worksheet reference. Scalars intersect at the
caller. Whole `INDEX` arguments to `SUM` read the area, count logicals,
skip text and keep column-order errors. An omitted position is zero and
leaves the axis unrestricted. Cell/literal arithmetic (`+`, `-`, `*`,
`/`, `%`) coerces numeric, logical, ISO date and clock text. Positions
truncate within signed bounds. Worksheet comparisons keep Calc's approximate
number/text rounding. Elsewhere Excel can choose a different position for
numeric text near integers.

Worksheet, defined and authored-array `OFFSET` accept live names, nested
`OFFSET`, explicit same-sheet ranges/intersections and reference-form
`INDEX`/`IF`/`CHOOSE`. `INDEX` accepts same-sheet lists and two-argument
row-vector selection. `IF`/`CHOOSE` need scalar selectors and contiguous
branches, with `#N/A` also in `IF`. Scalar/disjoint anchors require loss
permission. Positions use Calc near-integer rounding. Empty offsets default
to zero, omitted/empty sizes to anchor size and explicit sizes must round
positive. Calc checks direct-reference/literal coercion in reverse argument
order.

Logical `OFFSET` array results become 1/0. Selected physical blanks can stay
empty in Calc and recalculate to zero in Excel. Authored-array `SUM` and
`SUMPRODUCT` count logicals and skip text across these references. Arrays and
`SUMPRODUCT` report invalid geometry as `#VALUE!` and keep valid-cell errors.
Other array consumers and formulas needing multiple generated scopes require
loss permission. See [validation](#validation) for list sources and
[saved results](#defined-names-and-saved-results) for cache errors.

### Finance

#### Scalar cash flow and depreciation

Default-calendar scalar finance functions accept one-sheet `INDEX` and
intersect row, column and area results at the caller. Multi-area choices
require loss permission.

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

Whole-cell Calc `FV` accepts `IRR` on a local vertical range and
live local guess, or six-operand `RATE`, as its entire rate. `RATE` and
other `FV` operands accept local cells or literals, including omitted
optional `FV` operands.

`SLN`/`SYD` intersect rows, columns, whole axes and foreign rectangles
at the caller. Misses give `#VALUE!` before coercion. `SUMPRODUCT` and
paired statistics take rectangles and live `INDEX` slices (including
under `IFERROR`/`ISERROR`) of matching reduced shape. Depreciation
broadcasts singleton axes and gives `#VALUE!` beyond shorter axes.
Arithmetic (`+`, `-`, `*`, `/`, `%`) crops unequal nonsingleton
axes and takes cells and numeric/error literals. Other array consumers
require loss permission. Excel can reject numeric text like `1E308`.

#### Schedules and returns

| Function | Inputs and evaluation |
| --- | --- |
| `FVSCHEDULE` | Scalar rates, constant arrays, areas, intersections and `INDEX`. Ranges and arrays skip text, coerce logicals and give `#VALUE!` for errors. Scalars coerce numerically and propagate errors. Bare names, unreduced computed areas and unions need loss permission. |
| `IRR` | Skips blanks and text. Areas, named sequences and `INDEX` allow up to 1,048,576 cells. A one-cell name gives `#VALUE!`. The guess selects the root, with up to 20 iterations. Non-convergence gives `#NUM!`. Mapping saved `Err:523` to `#NUM!` needs loss permission. |
| `MIRR` | Accepts arithmetic on literal arrays and counts zero and logicals as periods. Errors propagate. A missing sign gives `#VALUE!`. Undefined discounts or fractional powers of negative ratios give `#NUM!`. Conditional or computed worksheet areas need loss permission. |
| `NPV` | Discounts from period one. Areas read by row and skip blanks and text. Constant arrays read by column and require numbers or logicals, each taking one period, including zero and false. Missing scalars count as zero and scalar text gives `#VALUE!`. Named areas and `INDEX` over explicit areas allow 1,048,576 cells. Larger explicit areas and computed-area intersections need loss permission. |
| `XNPV` | Needs equal schedule lengths and at least two pairs. Text and blanks count as zero and logicals as 0/1. Rate errors propagate. Invalid schedules or discounts give `#VALUE!`. |
| `XIRR` | Needs both payment signs. Omitted or empty-text guesses use 10%, and blank cells use zero. Invalid schedules and non-convergence give `#VALUE!`. Nested calls need loss permission. |

`IRR` and `MIRR` read by column. `XNPV` and `XIRR` pair by row and use truncated
dates, the first date and a 365-day year. Multi-sheet areas and unions need loss
permission in `IRR`, `NPV`, `XNPV` and `XIRR`.

Recalculation needs `LET`, `SEQUENCE` and `FILTER` for `IRR` and `NPV`, plus
`HSTACK` for `NPV`. `XNPV` needs `LET` and `SEQUENCE`. Excel uses `REDUCE`
and `LAMBDA` for `RATE` and `XIRR`. Calc recalculates these two natively.

### Scalar and text functions

Worksheet `LET` accepts one or two locals bound to `N(cell)`, numeric literals
or arithmetic over earlier locals. It requires a direct cell read via `N`.
The body accepts numbers, locals and arithmetic. Other bindings, nesting
and array contexts require loss permission.

#### Text conversion

Excel uses Microsoft 365 regex functions for these parsers.

| Function | Live inputs and limits |
| --- | --- |
| `VALUE` | Qualified en-US numbers, currency, percentages, dates and clocks at the default epoch. Two-digit year window and array `MAP`. Excel gives `#NUM!` for nonzero subnormals. Editable text in names or validation, unions and multi-sheet references require loss permission. |
| `NUMBERVALUE` | Editable text and separators, with Calc rules for omitted separators, pre-decimal grouping, XML whitespace and trailing percentages. Excel uses text functions and can give zero for subnormals, `#VALUE!` or 15-digit rounding for large values. |
| `DATEVALUE`, `TIMEVALUE` | Scalar dates, clocks and date-times, with editor-local spellings. `DATEVALUE` requires the default epoch and applies the two-digit year window to short numeric and month-name dates. `TIMEVALUE` requires default date settings. |

`FIXED` supports grouping and `DOLLAR` uses local currency and an en-US leading
minus. Both use editor separators and floor editable scalar precision in −15 to 15.
The default is two places. Explicit empty `DOLLAR` precision gives zero.
Excel can give `#NUM!` on scaling overflow and `#VALUE!` for extreme finite currency.

`TEXT` accepts editable worksheet scalars and literal pictures up to 128
characters. `IF`, `IFERROR`, `IFNA` and `CHOOSE` can select eligible
pictures. Other format codes and arbitrary format text require loss permission.

| Picture | Supported forms |
| --- | --- |
| Number | Decimals, grouping, scaling, percentages, scientific notation, quoted affixes, sign and zero sections, and two-section negative thresholds. |
| Calendar | Default epoch and Julian-to-Gregorian cutover. `yyyy-mm-dd`, `yyyy/mm/dd`, `dd.mm.yyyy`, both slash orders with two- or four-digit years, `yy`, `yyyy`, `mmm`, `mmmm`, `ddd`, `dddd` and `NNNN`. Editor-local names and separators. Excel uses Microsoft 365 regex for date text. |
| Clock and elapsed time | Hours, minutes, seconds, AM/PM and up to nine fractional second digits. Standalone `[hh]:mm:ss` and similar pictures show signed elapsed time, with `#FMT` above 4,294,967,295 seconds. A full date can prefix a clock with a space or quoted or escaped `T`, with visible brackets. Date prefixes and potentially nonnumeric operands require the default epoch and qualified two-digit year window. |
| Mixed fractions | One to three `?` positions on each side of `# ?/?`, or a fixed denominator 1–9999 without leading zeros. Calc padding and rounding, with `#FMT` at magnitude ≥2³². Editable date-text coercion needs the clock profile's date settings. Excel uses Microsoft 365 arrays for variable denominators. |

`COM.MICROSOFT.TEXTJOIN` and `COM.MICROSOFT.CONCAT` accept scalars and
rectangles. Unions and 3-D ranges require loss permission.

`TEXTJOIN` allows rectangular delimiters, a scalar skip-empty flag and 252 text
arguments. Whole-cell Calc `TEXTJOIN` with a literal text delimiter and `TRUE()` or
`FALSE()` accepts literals, direct local cells and ordered local ranges. A
single-cell array preserves editable ranges, blanks, error order and Boolean
`1` or `0`. Other rectangular fields use native Boolean coercion. Multiple-field
translations above 8,192 characters keep native `TEXTJOIN` with loss permission.

Whole-cell `IF` can select an eligible `TEXTJOIN` or literal text when `ISBLANK`,
`ISERROR` or `ISNA` tests a direct local cell. `IFERROR` and `IFNA` require
eligible `TEXTJOIN` first and accept the same fallbacks. A direct local fallback
cell requires loss permission because deletion and reopening can change its type.
The combined formula limit is 8,192 characters.

`CONCAT` reads rows in order, treats omissions as empty text and accepts more than
253 arguments. `CONCAT`, `TEXTJOIN` and `CONCATENATE` preserve operand order. Editors
control coercion and text length. Eligible conditional character offsets, joins and
reductions such as `SUM(LEN(...), LEN(...))` stay live in one formula. `EXACT` returns
an editable logical result.

`ORG.LIBREOFFICE.REGEX` keeps worksheet text and match positions editable.
General patterns use Microsoft 365 regex in Excel. Supported syntax includes
case-sensitive literals, ranges, nested unions, intersections and differences,
common Unicode properties, groups, alternation, quantifiers, anchors and numbered
or named replacement captures. `IF`, `IFERROR`, `IFNA` and `CHOOSE` can select
authored patterns and replacements.

Later matches generally require a consuming or empty pattern. A standalone `REGEX`
call with direct subject and occurrence cells, a literal consuming pattern and optional
literal replacement range-checks the raw occurrence and truncates toward zero.
With a live subject, bare `^`, `\A`, `\z`, `$` and `\Z` accept a direct occurrence
or `g` flag cell and optional plain literal replacement. The first three also
accept literal `g` or a second occurrence, which leaves text unchanged on
replacement and gives `#N/A` on extraction. `$` and `\Z` match at the end and before
a final terminator, counting CRLF together.

Calc can omit rich-text LF/CRLF on XLSX read and retains formula-produced line
breaks. Unsupported syntax, excess Excel regex nesting and unbounded patterns
or replacements require loss permission.

| Scalar function | Character rules |
| --- | --- |
| `CLEAN` | Removes control and unassigned Unicode characters with `LET` and Unicode regex. Blank → empty text, logical → `1` or `0`. Errors propagate. Editor-specific Unicode assignments and decimal separators. |
| `CHAR` | Truncates numbers in [0, 256) to bytes and maps bytes above 127 to U+FFFD. |
| `CODE` | First encoded byte of the leading UTF-16 code unit. Empty text and surrogates give zero. |
| `UNICHAR` | Number to text, including NUL, noncharacters and isolated UTF-16 surrogates. Excel uses `REGEXREPLACE` for NUL and noncharacters. |
| `UNICODE` | First code point, including isolated surrogates. Logical → `1` or `0`. A hidden worksheet preserves Calc leading-digit rounding for normal finite numbers. Subnormals use the editor decoder. |

`CHAR` and `CODE` follow Calc UTF-8 rules and use Microsoft 365 regex in Excel.
Explicit areas and unions require loss permission. With default calendar settings,
`CLEAN` and `UNICHAR` accept worksheet `INDEX` with a live scalar selector. Zero
positions intersect the caller. Areas without a scalar selector need loss permission.

#### Numerals and radices

These conversions use `LET`. `ROMAN`, `ARABIC`, `DECIMAL` and `BASE` intersect
scalar worksheet references and support qualified elementwise reductions.
`ARABIC` and `DECIMAL` also use modern arrays. Explicit reference operators and
multi-sheet ranges require loss permission, as do defined expressions and
validation formulas for all these conversions except `ROMAN`.

| Function | Rules |
| --- | --- |
| `ROMAN` | 0–3999 in modes 0–4. Zero gives empty text. Omitted or blank mode → 0. Calc approximation and coercion, including logical modes 0/1. With default epoch, ISO dates use Calc serials, including January and February 1900. |
| `ARABIC` | Case-insensitive Calc ASCII numerals for 0–3999. Blank or empty text → 0. Invalid numerals, numbers and logicals give `#VALUE!`. |
| `DECIMAL` | Case-insensitive ASCII digits in bases 2–36. Leading spaces or tabs, hexadecimal `x`/`0x` and `h`, binary `b`. Blank or empty text → 0. Invalid digits give `#VALUE!`. Large values use editor binary64 precision. |
| `BASE` | Zero-padded nonnegative numbers in bases 2–36, with Calc coercion and approximate floor. Excel preserves unsigned integers below `2^64`. Wider values use `SCAN` and wide array elements use `MAP`. Literal widths over 32,767 that produce text require loss permission. Edited widths beyond that give `#VALUE!`. |
| Signed radix conversions | Up to ten ASCII binary, octal or hexadecimal digits with two’s-complement signs. Truncated width 1–10. Empty text omits width, blank width cells use zero and give `#VALUE!`. Calc rounding includes flooring negative `DEC2HEX` fractions. Worksheet intersection for first-operand ranges, scalar widths for elementwise constant arrays. Excel uses `REGEXTEST` for numeric and date text. |

Signed radix conversions include `BIN2DEC`, `BIN2HEX`, `BIN2OCT`, `DEC2BIN`,
`DEC2HEX`, `DEC2OCT`, `HEX2BIN`, `HEX2DEC`, `HEX2OCT`, `OCT2BIN`, `OCT2DEC`
and `OCT2HEX`.

#### Type and reference tests

With a `LibreOffice/` generator tag, standalone `ISNUMBER` on a live cell counts
logicals as numbers and returns false for blanks, text and errors. A whole scalar
`IF` can use it with literal or direct-cell arms, cell negation or the tested cell
times a numeric literal.

Standalone Calc `COUNT` counts logicals in direct local cells and ordered local
ranges. It skips blanks, text and errors. Separate arguments and local union (`~`)
members count independently, including repeats and overlaps. Deleting a complete
union member makes the count zero.

| Whole-cell use | Supported operands |
| --- | --- |
| Arithmetic | Negate a direct reference or union count. Use `+`, `-`, `*` or `/` with a literal number or between two direct local union counts. |
| Comparison | Two direct local union counts, or a direct count and a nonnegative integer through 2^53 in either order. Two-union arithmetic and comparisons allow parentheses. |
| `IF` on a comparison | With one direct reference or union count, use scalar literals, direct cells or literal errors. With separate arguments, use text literals or `TRUE()`/`FALSE()`. Two-union comparisons allow a pair of text literals or a pair of Boolean literals. |
| `NOT`, `N` | Negate a whole two-union comparison or convert it to 1/0. |
| `AND`, `OR` | Exactly two two-union comparisons. `IF` arms can be a same-kind text, Boolean or numeric pair, text with `NA()` or 1/0, two errors, or one numeric literal with `N(cell)` on a direct local cell. |

Only the selected `IF` arm supplies a result, including `#REF!` for deleted `N(cell)`.
Excel drops deleted separate COUNT arguments immediately. Calc shows `#REF!` until
reopen and can then display a selected number as logical when arms contain numbers or
live cells. Lossy whole-cell `IFERROR(COUNT(...), literal)` counts logicals and accepts
separate direct local references with a text or signed numeric fallback. After deletion
Excel can count surviving arguments while Calc selects the fallback. Formulas above the
XLSX length limit keep native `COUNT` with loss permission.

| Function | Conversion and limits |
| --- | --- |
| `XOR` | True for an odd number of nonzero numbers or true logicals. Ranges, names and union members skip text and blanks. Direct text, array text or no usable values gives `#VALUE!`. Omissions are false. Argument arithmetic uses scalar intersection. |
| `TYPE` | Number 1, text 2, logical 4, error 16, array 64. Formula references use evaluated types, including logical predicates and qualified scalar `IF` branches. Scalar computed-pattern `XLOOKUP` keeps code 8 for successful formula references. Calc can import stored XLSX logicals as 8 or repeat an array type code in `SUMPRODUCT` where Excel uses one scalar code. Scalar areas intersect the caller and give `#VALUE!` on a miss. Unions and multi-sheet ranges require loss permission. |
| `N`, `T` | `N` keeps numbers, maps logicals to 1/0 and text or blanks to zero. `T` keeps text and maps numbers, logicals and blanks to empty text. Both propagate errors. Explicit multi-cell areas and reference operators need loss permission. |
| `ISFORMULA`, `ISREF` | `ISFORMULA` accepts single-cell references, qualified names and reference expressions, including formulas that return errors. Values and invalid selections give false. Nested scalar `IF`, `IFERROR`, `IFNA` and `CHOOSE` keep selection, including omitted `IF` arms and live `INDEX` over names. Explicit multi-cell operands and reference operators need loss permission. `ISREF` accepts ranges, unions and cells with errors. In the default calendar both accept live scalar worksheet `INDEX` positions. `ISFORMULA` intersects the caller at zero positions. |

`ERROR.TYPE` classifies seven standard errors and otherwise gives `#N/A`. Whole scalar
`SQRT`, `LN`, `LOG10` and `LOG` keep Calc's `#N/A` domain classification directly or
inside one `IFNA` with a literal or qualified error fallback. For two-argument `LOG`,
a first-operand error literal beats a computed base error. Direct multi-cell areas, unions
and `ORG.OPENOFFICE.ERRORTYPE` require loss permission.

`ERROR.TYPE` also classifies selected math over literals, qualified errors and direct cells.

| Selection | Requirements |
| --- | --- |
| `IF`, `CHOOSE`, `IFERROR`, `IFNA` | Lazy branches. Classified fallbacks need a direct-cell or qualified constant `CHOOSE` selector or `IFNA` primary. `IFERROR` catches primary domain errors. |
| `SWITCH` | Numeric literal keys and a direct-cell or qualified constant selector, including typed keys for live cells. Optional default uses ordinary result mapping. |
| `IFS` | Direct math arms with one live direct-cell condition and optional `TRUE()` fallback. Other results must be qualified constants. [Predicate and result types](#formulas-and-names) |

Saved `[#REF!]` references and `#REF!` literals keep their errors in value expressions and
handlers. Geometry queries on saved errors give Calc `Err:504` and Excel `#VALUE!`.
`OFFSET` checks position or size first. Absent sheets give `#REF!` for cells and `#NAME?`
for ranges. `IFERROR` catches calculated errors and passes a selected absent cell reference
through. A selected absent-sheet operand in a union gives a catchable error.

Scalar `SUM` accepts a union with one `IF` choosing between two single cells, at most
one absent. Conditions include compiled scalar comparisons, `TRUE()`, `FALSE()` and `NA()`.
Two live choices also allow `ISBLANK`, `ISTEXT`, `ISERROR` and `ISNA` on a live cell.
Parentheses and extra numeric literals qualify. Order, repeats and numeric counts of
logicals survive. A bare cell condition with an absent choice needs loss permission for
editor text coercion differences.

| Complete reference argument | Result |
| --- | --- |
| `:` | Outermost live endpoints across sheets and all endpoints in a list. |
| `!` | Intersects bracketed single-sheet references, qualified selectors and cross-sheet ranges from live selectors. Lists keep all nonempty pairs. Empty → `#NULL!`. Native 3-D grid intersections need loss permission. |
| `~` | All areas across sheets, including duplicates and overlaps. |

`SHEET` indexes the current sheet, the first referenced sheet or a case-insensitive name.
`SHEETS` counts authored sheets in a reference or workbook. Calc adds multi-argument spans
with repeats and overlaps. 3-D endpoints follow sheet moves. Both functions skip generated
tabs after moves. Generated ordinal tabs avoid referenced names. Invalid types and missing
names give `#VALUE!`. Operand errors propagate. Sheet queries return an index or count for
one surviving area and `#VALUE!` for more. `AREAS` counts areas regardless of contents,
treating a 3-D range as one. Scalar inputs give `#VALUE!`. Named `AREAS` operands need loss
permission.

`CELL`, `AREAS`, `SHEET`, `SHEETS`, fixed `OFFSET` and qualified `INDEX` retain resolved union
errors. Scalar `IFERROR` and `IFNA` can select their references, including through scalar
`IF` or `CHOOSE`. Array error tests and unknown primary extents need loss permission.

On absent or failed anchors, `OFFSET` accepts scalar `IF` positions and sizes that select
bounded integers or explicit errors. `ERROR.TYPE` classifies the call directly or inside
`IFNA` with a literal or qualified explicit error fallback. Live fallback cells, classifier
arithmetic, raw cell positions and live range geometry with an absent endpoint need loss permission.

`CELL` accepts literal `COL`, `ROW`, `SHEET`, `ADDRESS`, `CONTENTS` and `TYPE`. It reads
the top-left cell of a single-sheet range, fixed range name or qualified `INDEX`, `OFFSET`,
`IF`, `CHOOSE`, `IFERROR` or `IFNA` reference. Scalar error selectors intersect the caller.
Failed references propagate errors. Out-of-grid `OFFSET` uses native editor errors.

| Query | Result |
| --- | --- |
| `ADDRESS` | Absolute A1 text with rename-aware cross-sheet qualifiers. Excel uses Microsoft 365 text and regex functions. |
| `CONTENTS` | Numeric blanks and logicals, other values and errors unchanged. |
| `TYPE` | `b` for blanks, `l` for text including empty strings, `v` for numbers, logicals, error cells, self references or omission. |

Omitting a position or `ADDRESS` reference uses the formula cell. Explicit empty
references give `#REF!`. Omitted `CONTENTS` is circular and needs loss permission,
as do unsupported properties.

#### Arithmetic and rounding

Live recalculation uses `LET`. Direct transpose dimensions and fixed scalar matrix
calculations in defined expressions or validation bounds can use simpler formulas. Unreduced ranges
in scalar-only groups need loss permission.

| Functions | Rules |
| --- | --- |
| `BITAND`, `BITOR`, `BITXOR`, `BITLSHIFT`, `BITRSHIFT` | Floor scalars. Masks and shift inputs must round to unsigned 48-bit integers. Negative counts reverse direction. Wide right shifts clear the value. Left shifts multiply by powers of two within editor limits. |
| `COT`, `CSC`, `SEC` | Scalar radians reduced for precision near poles. Magnitude above 2⁶⁴ → `#VALUE!`. Zero in `COT` and `CSC` → `#NUM!`. |
| `DELTA`, `GESTEP` | Test numeric equality or a threshold. Omitted or empty-text second operands use zero. |
| `EVEN`, `ODD`, `ISEVEN`, `ISODD` | Scalar errors propagate. `EVEN` and `ODD` approximate near integers, round away from zero, coerce numeric and logical text and use zero for blanks. Predicates accept numbers and logicals. Text and blank references give errors. With default calendar settings, live `INDEX` selects cells or calculations over one worksheet range. Zero selects a row, column or area for caller intersection. |
| `QUOTIENT`, `MROUND` | Two scalars. `QUOTIENT` approximates near integers before truncation. `MROUND` follows Calc for opposite signs and decimal midpoints. Blanks use zero. Formula-empty text, overflow and valid division by zero give `#VALUE!`. A valid zero multiple gives zero. Calc can reorder operand errors when importing an `IF` or `CHOOSE` reference selector. |
| `MOD` | Calc approximate floor and subtraction preserve the divisor sign. Zero divisor → `#DIV/0!`. Non-finite or out-of-range results → `#VALUE!`. Blank and explicit empty arguments use zero. Worksheet intersection and elementwise `SUMPRODUCT` within editor numeric limits. |
| `MUNIT` | Identity matrix with one scalar dimension, Calc numeric coercion and near-integer floor. Unqualified array shapes require loss permission. |

Determinants, inverses and products accept numbers and logicals. Text and blanks
give `#VALUE!`. Computed matrices need worksheet arrays. Defined expressions and validation bounds
need fixed scalars.

| Functions | Matrix rules |
| --- | --- |
| `MDETERM` | Square matrices. Computed matrices cannot share a scalar formula with implicitly intersected ranges or names. Extreme or near-singular determinants can vary by editor. |
| `MINVERSE` | `MDETERM` constraints. Inverse for array consumers or fixed result ranges. Native singular-inverse errors become `#VALUE!` at zero determinant. |
| `MMULT` | Worksheet arrays. Expression errors take precedence. Mismatched dimensions give `#VALUE!`. Matrix-cell errors propagate by result position. |

Array selection and reshaping can return a physical blank as empty text with loss
permission. This covers transpose, filter and its fallback, slicing, row and column
selection, expansion, stacks, flattening and wrapping. A literal flattening mode that
drops blanks avoids the fallback. Sorts need loss permission for possible text or error
keys, physical result blanks or some singleton type queries.

Expansion, flattening and wrapping keep caches for grid-ending control ranges in array
context. Outside array context, a constructed control array with an implicitly intersected
control range also keeps the cache.

| Functions | Selection and array rules |
| --- | --- |
| `TRANSPOSE` | Swaps worksheet rows and columns. Strict mode accepts known value-producing operands and direct dimension queries. Arrays can conflict with neighboring implicit intersections. |
| `COM.MICROSOFT.FILTER` | Positive numbers and true select rows or columns in a live mask. Text and errors give errors. Fallbacks accept values or arrays. Whole-cell scalar `COUNT(FILTER(...))` and `SUM(FILTER(...))` also allow blanks in a fixed local data column with a distinct row-aligned fixed local mask and numeric literal fallback. |
| `COM.MICROSOFT.SEQUENCE` | Row-major progression with live scalar dimensions, start and step. Valid omitted or empty slots use 1. Dimensions use Calc approximate floor and XLSX grid bounds. Fixed result rectangles stay fixed. |
| `COM.MICROSOFT.SORT` | Sorts rows or columns by live field indexes and orders, including matrix controls. The first occurrence sets a field’s order. Strict mode accepts qualified numeric and logical fields with companion text. Matrix direction flags require loss permission. |
| `COM.MICROSOFT.SORTBY` | Sorts by live row or column keys with stable ties, scalar orders and fixed result rectangles. Strict mode accepts numeric and logical constant keys and supported type predicates. Matrix orders require loss permission. |
| `COM.MICROSOFT.UNIQUE` | Live scalar flags select the first occurrence of each row or column, or only unique occurrences. Strict mode accepts qualified numeric, logical and simple text keys. Physical blanks, locale-sensitive keys and matrix flags require loss permission. |
| `COM.MICROSOFT.TAKE`, `COM.MICROSOFT.DROP` | Live scalar counts slice rectangles and keep fixed extents. Positive from start, negative from end, omitted keeps axis. With loss permission, a whole-cell Calc 4×3 array over a fixed local 4×3 reference plus zero, a fixed local two-row count range and column count 1 keeps both count cells. XLSX can exclude inserted cells between them and change the Calc result. Other multi-cell counts keep caches. |
| `COM.MICROSOFT.CHOOSEROWS`, `COM.MICROSOFT.CHOOSECOLS` | Live signed scalar or rectangular indexes select, reorder or repeat axes. Matrices read down each selector column. |
| `COM.MICROSOFT.EXPAND` | Pads a rectangle with live value and dimensions, reading dimension arrays per output. Omitted axes keep size. |
| `COM.MICROSOFT.HSTACK`, `COM.MICROSOFT.VSTACK` | Append live values and rectangles. Unequal inputs leave `#N/A` gaps. Referenced errors stay in place. |
| `COM.MICROSOFT.TOCOL`, `COM.MICROSOFT.TOROW` | Flatten in row or column order with live flags, including arrays read per output. Ignore modes drop physical blanks and errors separately or together. Formula-empty text stays. Empty selections give `#N/A`. The unfiltered vector must fit the XLSX axis. |
| `COM.MICROSOFT.WRAPCOLS`, `COM.MICROSOFT.WRAPROWS` | Wrap vectors into columns or rows with live count and padding, including arrays read per output. Count can exceed vector length. Omitted padding → `#N/A`, explicit empty → zero. XLSX grid limits apply. |
| `COM.MICROSOFT.TEXTBEFORE`, `COM.MICROSOFT.TEXTAFTER` | Live delimiter matches break rectangular ties in column order. Negative instances count backward through forward matches. Case mode, end matching and fallback stay live. Other operands are scalar. Match arrays must fit the XLSX grid. |
| `COM.MICROSOFT.TEXTSPLIT` | Splits rows, then columns. Live delimiter rectangles read text and break ties in column order. Empty-field and case modes stay live. Text, modes and padding are scalar. Uneven rows take text padding or `#N/A` when omitted. Intermediate arrays and formula must fit XLSX limits. |

| Functions | Numeric rules |
| --- | --- |
| `GCD`, `LCM` | Scalars, ranges, unions, names and integer constant arrays stay live. Ranges skip text and blanks. Scalar coercion keeps numbers and logicals and uses zero for omissions. Negatives give `#VALUE!`. `LCM` divides before multiplying and rounds intermediates to editor precision. Range or name reductions and more than two operands use `REDUCE` and `LAMBDA`. |
| `SQRT`, `LN`, `LOG10`, `LOG`, `ASIN`, `ACOS`, `EXP` | Calc coercion and intersection, including elementwise `SUMPRODUCT`. Blank and empty literal cells use zero. Formula-produced empty text, negative square roots, nonpositive logarithm inputs and invalid bases give `#VALUE!`. One-argument `LOG` uses base ten. Two-argument `LOG` uses zero for an empty argument. |
| `FACT`, `FACTDOUBLE` | One scalar with Calc near-integer rounding. Rounded values above 170 or 300, respectively, give `#VALUE!`. `FACT` rejects negatives. |
| `COMBIN`, `COMBINA`, `PERMUT` | Calc near-integer floor. Oversized selections fail, including `COMBINA`. `COMBINA(0;0)` gives zero. Uses `SEQUENCE`. See matrix `PERMUT` below. |
| `PERMUTATIONA` | Calc near-integer floor on both operands. Negative inputs → `#VALUE!`, zero selections → one. In `SUMPRODUCT`, paired statistics and supported matrices, singleton axes broadcast and missing positions in unequal operands give `#VALUE!`. Unequal arrays use `SEQUENCE`. |
| `MULTINOMIAL` | Scalars, rectangular ranges and constant arrays. The first operand uses Calc’s signed 32-bit coercion. Later operands round separately. Excel also uses `LAMBDA`, `REDUCE`, `HSTACK` and `SEQUENCE`. Unions and 3-D ranges require loss permission. |

Directed rounding uses `LET`, Calc near-integer approximation and the operand signs
even if their product underflows.

| Forms | Sign and mode |
| --- | --- |
| `CEILING`, `FLOOR` | OpenFormula sign constraint. Significance defaults to one. Explicit zero yields zero for valid operands. Mode changes rounding direction for negative values. |
| `CEILING.MATH`, `FLOOR.MATH` and their `COM.MICROSOFT.` aliases | Ignore the significance sign and accept mode. |
| `CEILING.PRECISE`, `FLOOR.PRECISE`, `ISO.CEILING` and their `COM.MICROSOFT.` aliases | Absolute significance and mathematical direction. |
| `COM.MICROSOFT.CEILING`, `COM.MICROSOFT.FLOOR` | Legacy two-argument rules allow positive significance for negative values. Legacy `FLOOR` with zero significance and a nonzero value gives `#VALUE!`. |

`ACOT`, `DEGREES`, `RADIANS` and hyperbolic functions take one scalar with editor
precision, coercion and domain errors. `ACOT` returns principal radians. `COTH`, `SECH`
and `CSCH` use `LET` with reciprocals of `TANH`, `COSH` and `SINH`. `COTH` and `CSCH`
give numeric errors at zero.

`POWER` and `^` keep grouping and Calc scalar coercion with `LET` as needed.
A single retained scalar power parses text in Calc's calculation locale and keeps
Excel coercion. Eager concatenation can share the binding, including a scalar power
used directly as the base of a power with a positive literal exponent. A complete
scalar `CHOOSE` can select two to thirty positive normal literal bases and their
corresponding direct local exponents before coercion, using a local selector.
Thirty is Calc's arm limit. Shared formulas must fit XLSX limits.

Zero to the power zero gives one. Negative bases accept integer exponents and approximate reciprocals of odd integers. Matrix powers use Calc coercion and errors, broadcast
singleton axes and crop other axes to the shorter extent with `TAKE`. Odd roots need one matrix operand. Calc's numeric range can vary with platform and grouping.
Excel gives `#NUM!` when nonzero bases and exponents underflow its normal range.
Editors can differ near numeric limits and for subnormals.

Matrix `PERMUT` in `SUMPRODUCT` and paired statistics uses `PERMUTATIONA` shape rules
and Calc multiplication order. Overflow gives `#NUM!`. Direct operands and products
of live calls keep shared factors, grouping, errors and overlapping positions on unequal
non-singleton axes. Products of three or more calls accept `INDEX` over a rectangle
with in-range integer literals selecting a cell, row, column or full range.
Recalculation uses `VSTACK`, `HSTACK` and `TAKE`.

#### Product sums and subtotals

`SUMPRODUCT` evaluates computed operands once and sums products at matching positions.
Unequal dimensions give `#VALUE!`. Logicals count as 1/0, blanks and text as zero.
Errors propagate even beside zero. Depreciation slices skip positions with text and
any errors there. Arithmetic and comparisons broadcast scalars. Rectangular constants
must fit formula limits and the 255-argument limit.

Wide calls keep literals and references direct and split computed operands into `LET`
scopes, which Calc can reject in compound formulas. An outer `SUMPRODUCT` with a
numeric literal as its other operand can keep a wide call in literal addition or a
scalar `IF` true arm with a numeric literal or qualified error alternative.

`SUBTOTAL` uses literal codes 1–11 or 101–111 with explicit same-sheet references.
Both skip mapped filter hides and nested subtotals. Codes 101–111 also skip manual
hides. XLSX can lose the distinction with codes 1–11. Manual hides inside a mapped
AutoFilter and filter hides outside it keep the saved value with loss permission.

`COM.MICROSOFT.AGGREGATE` uses literal codes and options over one ordered local
rectangle with explicit range syntax, including `A2:A2`. Codes COUNT (2), COUNTA
(3) and SUM (9) support options 0–7. Excel reduces in column order and counts
logicals as 1/0 in numeric reductions. Single-cell `INDEX` ranges preserve visibility
and nested exclusions. Calc retains range identity after shrink and reopen. Manual
hides in a live filter can change Excel's upstream `SUBTOTAL` result.

Option 6 also supports the complete scalar calls below over up to 1,048,576 positions.
Their single-cell arrays count logicals as 1/0, include hidden and nested numbers,
and skip errors. Excel can round subnormals to zero. Growth above the limit gives
`#VALUE!` in Excel, with the variance and deviation exceptions below.

| Function code | Result and arguments |
| --- | --- |
| AVERAGE (1) | Sums down columns with compensation and Calc's final cancellation rule. An empty sample gives `#DIV/0!`. |
| MAX (4), MIN (5) | An empty sample gives zero. |
| STDEV (7), STDEVP (8), VAR (10), VARP (11) | Compensated mean and Calc approximate subtraction before squaring residuals. Excel retains normal results with subnormal squares. Sample needs two values, population one, otherwise `#DIV/0!`. Beyond the vector limit Calc still reduces. Excel gives `#NUM!` when enough values qualify. Full range deletion keeps `#REF!` after reopening. |
| MEDIAN (12) | Halves the sum of the two center values for even samples. Empty samples give `#VALUE!`. |
| MODE (13) | Smallest tied mode, or `#VALUE!` without repeats. Full range deletion gives `#REF!` through reopening. |
| LARGE (14), SMALL (15) | Direct rank cell on the formula sheet propagates errors. Empty or invalid rank gives `#VALUE!`. Calc integer approximation rounds positive ranks up for LARGE and down for SMALL. |
| QUARTILE.INC (17) | Literal integer 0–4, direct selector cell on the formula sheet, or that cell plus zero. Calc approximate floor on live selectors. Empty sample gives `#VALUE!`. |
| QUARTILE.EXC (19) | Live literals, direct cells, `cell+0` and `IF(ISBLANK(cell), number, cell)`. Calc approximate floor before the 1–3 check. Selector errors precede a deleted sample range. |
| PERCENTILE.INC (16), PERCENTILE.EXC (18) | Live scalar selectors including literals, direct cells, arithmetic and `IF(ISBLANK(cell), number, cell)`. Selector errors precede range reads. INC includes 0 and 1. EXC requires an interior percentile and rank inside the sample, e.g. `0.5` for one value. |

Quartile 2 gives the median. Other quartiles and percentiles interpolate adjacent
ranks. With a saved `[#REF!]` sample, both percentile functions and QUARTILE.EXC
accept a direct local cell, numeric literal or `NA()`. QUARTILE.EXC also accepts
cell plus zero. Invalid numeric selectors give an invalid argument. QUARTILE.INC
otherwise reports the broken reference. Exclusive functions propagate selector
errors. After live deletion, XLSX can retain a selector error while reopened ODS
reports the reference error.

Other codes, bare data cells, computed ranges, multiple areas, defined expressions,
validation rules and authored arrays need loss permission.

### Statistical formulas

`FREQUENCY` keeps worksheet and array inputs live using `LET` and dynamic arrays.
Both arguments accept fixed rectangles and bracketed lists (repeats and cross-sheet
areas allowed). Inclusive column bins keep authored order and one overflow count.
The first duplicate gets the boundary count. Empty bins return one count. Referenced blanks
and text are skipped, logicals count as 1/0 and bin errors take precedence. Lists
exceeding the XLSX row limit, standalone horizontal bins, 3-D areas, computed list
members, defined expressions and validation rules need loss permission.

Excel numeric aggregates generally skip referenced blanks, text and logicals.
They coerce direct logicals and numeric text and propagate errors. A-functions
skip blanks and count text as 0 and logicals as 1/0. Direct areas and unions
as scalar selectors need loss permission.

Calc’s approximate floor applies to chi-square, t and F degrees of freedom and Poisson,
binomial mass/quantile, negative binomial and hypergeometric counts. Excel can differ or
give `#NUM!` at large counts. Chi-square and F quantiles preserve extreme tails and
accept [0, 1) on the left and (0, 1] on the right, returning zero at the included endpoint.
Beta functions need positive shapes and increasing bounds (default [0, 1]). `NORMDIST`,
`POISSON`, `EXPONDIST`, `BETADIST`, `GAMMADIST` and `CHISQDIST` default to cumulative.
An empty flag selects density/mass in the first four.

| Formulas | Domains and results |
| --- | --- |
| `NORMDIST`, `NORMINV`, `STANDARDIZE`, `LEGACY.NORMSDIST`, `LEGACY.NORMSINV`, `COM.MICROSOFT.NORM.DIST`, `COM.MICROSOFT.NORM.INV`, `COM.MICROSOFT.NORM.S.DIST`, `COM.MICROSOFT.NORM.S.INV` | Normal density, cumulative probability, quantiles and standard scores. |
| `LOGNORMDIST`, `LOGINV`, `COM.MICROSOFT.LOGNORM.DIST`, `COM.MICROSOFT.LOGNORM.INV` | Mean defaults to zero, deviation to one (empty deviation is zero). Nonpositive inputs give cumulative zero or density `#NUM!`. Inverse probabilities outside (0, 1) give `#NUM!`. |
| `POISSON`, `COM.MICROSOFT.POISSON.DIST` | Nonnegative count, positive mean. |
| `BINOMDIST`, `COM.MICROSOFT.BINOM.DIST` | Four arguments, mass or lower cumulative probability. Successes in [0, trials], probability in [0, 1]. Exact at zero trials and probability endpoints. |
| `BINOM.DIST.RANGE` | Native Excel mass for one count or an inclusive interval for two. Empty upper bound means zero. Pinned Calc may fail to import it. |
| `CRITBINOM`, `COM.MICROSOFT.BINOM.INV` | First count reaching the cumulative threshold. Zero trials or either zero probability gives zero. Other endpoints give the trial count. |
| `NEGBINOMDIST`, `COM.MICROSOFT.NEGBINOM.DIST` | Legacy mass accepts signed counts summing above one. Four-argument form needs nonnegative failures and positive successes. Both accept probability endpoints. Excel can retain small probabilities Calc rounds to zero. |
| `HYPGEOMDIST`, `COM.MICROSOFT.HYPGEOM.DIST` | Fifth argument selects cumulative probability (optional for `HYPGEOMDIST`). Valid impossible outcomes have zero mass. Large-population fallback covers sample or success groups or complements up to 512. Array `MAP` can give `#NAME?` in pinned Calc. |
| `WEIBULL`, `COM.MICROSOFT.WEIBULL.DIST` | Density and cumulative probability for inputs ≥0 and shape/scale >0. At zero, density is `1/scale` for shape 1, zero above 1 and `#NUM!` below 1. Scaling preserves small probabilities and wide finite densities. |
| `EXPONDIST`, `COM.MICROSOFT.EXPON.DIST` | Positive rate, zero for negative inputs, with small probabilities and finite tail densities retained. |
| `GAMMA`, `GAMMALN`, `COM.MICROSOFT.GAMMALN.PRECISE` | Gamma accepts positives and negative nonintegers, retaining precision near integer poles. Log gamma needs positives and retains small results near 1 and 2. |
| `ERF`, `ERFC`, `COM.MICROSOFT.ERF.PRECISE`, `COM.MICROSOFT.ERFC.PRECISE` | Error and complementary error functions. A second `ERF` argument supplies a signed interval’s upper endpoint (empty or omitted uses one argument). Preserves precision in narrow intervals and same-sign tails. |
| `FISHER`, `FISHERINV` | Correlation transform on (−1, 1), inverse for any finite input. Both act pointwise in authored arrays. |
| `GAMMADIST`, `COM.MICROSOFT.GAMMA.DIST` | Density/cumulative probability, positive shape and scale. Negative inputs give zero for `GAMMADIST`, `#NUM!` for the Microsoft spelling. Zero gives density `#DIV/0!` at shape <1. Finite tails and precision around large means survive. |
| `GAMMAINV`, `COM.MICROSOFT.GAMMA.INV` | Quantiles on [0, 1) with positive shape/scale and precision at small values. Normal approximation from shape 8,192. |
| `CHISQDIST`, `COM.MICROSOFT.CHISQ.DIST` | Left tail or density, zero at origin. Negative inputs give zero in OpenFormula and `#NUM!` for Microsoft, which limits degrees of freedom to 10¹⁰. |
| `LEGACY.CHIDIST`, `COM.MICROSOFT.CHISQ.DIST.RT` | Right-tail probability. OpenFormula gives one for nonpositive inputs. Microsoft spelling gives `#NUM!` for negatives. Large degrees of freedom use a scaled gamma-tail approximation. |
| `CHISQINV`, `LEGACY.CHIINV`, `COM.MICROSOFT.CHISQ.INV`, `COM.MICROSOFT.CHISQ.INV.RT` | Chi-square quantiles use a normal-quantile expansion from 16,384 degrees of freedom. |
| `LEGACY.TDIST`, `COM.MICROSOFT.T.DIST`, `COM.MICROSOFT.T.DIST.RT`, `COM.MICROSOFT.T.DIST.2T` | Student’s t density and tails. Modern left/right forms accept signed inputs, legacy/two-tailed forms require nonnegative inputs. Small densities and tails retain precision. |
| `TINV`, `COM.MICROSOFT.T.INV`, `COM.MICROSOFT.T.INV.2T` | Student’s t quantiles for (0, 1), retaining precision in extreme tails. Two-tailed inverses also return zero at one. |
| `FDIST`, `LEGACY.FDIST`, `COM.MICROSOFT.F.DIST`, `COM.MICROSOFT.F.DIST.RT` | F density and tails with each floored degree in [1, 10¹⁰). Omitted or empty selector uses cumulative. Negative inputs give zero for `FDIST` and `#NUM!` otherwise. Pointwise tails use worksheet reshape and matrix functions within consumer array limits. |
| `FINV`, `LEGACY.FINV`, `COM.MICROSOFT.F.INV`, `COM.MICROSOFT.F.INV.RT` | F quantiles with the same degree bounds. |
| `BETADIST`, `COM.MICROSOFT.BETA.DIST` | Density and cumulative probability. Out of bounds, `BETADIST` zeros density and saturates cumulative probability. Microsoft spelling gives `#NUM!`. |
| `BETAINV`, `COM.MICROSOFT.BETA.INV` | Quantiles on [0, 1], endpoints return the respective bounds. Concentrated shapes use the authored interval. |
| `PHI`, `GAUSS` | Standard normal density and centered cumulative probability. Very large finite inputs yield zero density and signed one-half probability. Excel rounds subnormals to zero. |
| `CONFIDENCE`, `COM.MICROSOFT.CONFIDENCE.NORM`, `COM.MICROSOFT.CONFIDENCE.T` | Normal and t margins for alpha in (0, 1), positive deviation and sample size at least one after Calc’s approximate floor. Student’s t at size one gives `#DIV/0!`. Retains small probabilities and wide finite margins. |

Percentile, quartile, rank, percent rank, geometric/harmonic/trimmed means and A-functions
accept ranges, rectangular constants and unions of separate sample areas. `MODE`,
`PERCENTRANK`, `GEOMEAN` and `HARMEAN` need loss permission for 3-D samples and embedded unions.

| Formulas | Sample and selector rules |
| --- | --- |
| `MEDIAN` | Nonempty argument. Empty numeric samples give `#NUM!`. |
| `MODE` | `MODE.MULT` gives the smallest tied mode or `#N/A` without repeats. Logicals count as 1/0, omitted arguments as zero. Ranges, names, arrays and unions of separate references skip text/blanks. Direct text gives `#VALUE!`. Live samples use `LET`, optionally `SEQUENCE`. |
| `SMALL`, `LARGE` | Two nonempty arguments. Scalar ranks can use reductions such as `SUM(area)`. `SMALL` floors rank and `LARGE` rounds away from zero. Invalid ranks or empty numeric samples give `#NUM!`. |
| `PERCENTILE`, `QUARTILE`, `COM.MICROSOFT.PERCENTILE.INC`, `COM.MICROSOFT.PERCENTILE.EXC`, `COM.MICROSOFT.QUARTILE.INC`, `COM.MICROSOFT.QUARTILE.EXC` | Scalar selectors. Quartile indices are floored before validation. |
| `RANK`, `COM.MICROSOFT.RANK.EQ`, `COM.MICROSOFT.RANK.AVG` | Scalar value and order. Omitted/zero order sorts descending, otherwise ascending. `RANK.AVG` averages ties, others use the first tied rank. Direct sample text stays text. |
| `COM.MICROSOFT.MODE.SNGL`, `COM.MICROSOFT.MODE.MULT` | One explicit local sample column, including a range with identical relative endpoints. `MODE.SNGL` keeps an editable one-cell array on its own, with one added numeric literal, or as the first argument of `IFERROR` with a finite numeric literal fallback. `MODE.MULT` keeps a vertical authored array within the XLSX formula-size bound. Ties follow first occurrence. One mode fills the block, unused rows after several show `#N/A`. Both skip range text/blanks, count logicals as 1/0, propagate the first sample error and give `#VALUE!` without repeats. |
| `PERCENTRANK`, `COM.MICROSOFT.PERCENTRANK.INC`, `COM.MICROSOFT.PERCENTRANK.EXC` | Scalar value and precision (three significant digits by default, explicit value floored then ≥1). Interpolates distinct neighbors, uses first exact tie, gives 1 for a singleton match. |
| `GEOMEAN`, `HARMEAN` | `LET` checks errors before domain. At least one number, direct text gives `#VALUE!`. `GEOMEAN` accepts nonnegative values and returns zero if any is zero. `HARMEAN` requires positive samples and scales reciprocals. |
| `TRIMMEAN` | Trims both ends equally, including contiguous sheet spans. `LET` validates scalar cutoff in [0, 1) before sampling. Cross-sheet unions use `TOCOL` and `VSTACK`. Stacks over the XLSX row limit and 3-D union members need loss permission. |
| `STDEV`, `VAR`, `STDEVP`, `VARP` | Nonempty arguments. Sample variants use `n-1` with at least two numbers. Population variants use `n` with at least one and give zero for a singleton. |
| `AVEDEV`, `DEVSQ` | Mean absolute and summed squared deviations from the mean, respectively. Population sample/coercion rules, zero for a singleton. |
| `STDEVA`, `STDEVPA`, `VARA`, `VARPA`, `AVERAGEA`, `MINA`, `MAXA` | Use the A-function text and logical rules above. |
| `SKEW`, `SKEWP`, `KURT` | Sample/population skewness needs ≥3 numbers, adjusted excess kurtosis ≥4. `SKEWP` maps to `SKEW.P`. Excel gives `#DIV/0!` for too few values or zero spread. |

Saved caches survive. On recalc, Calc can include referenced logicals, reject direct
numeric text, zero empty deviations, give `#VALUE!` for invalid `SMALL`/`LARGE` ranks
or lose precision for nearby large values. Excel can round large midpoints or overflow
finite results. Empty samples and zero spread can differ by editor.

Explicit unions and sheet spans need loss permission for paired statistics and t, F
and chi-square tests. Shape mismatches usually give `#N/A` in regression/correlation,
`#VALUE!` in depreciation slices and `SUMX`. `SUMX` accepts rectangular constants.
Depreciation slices, `SUMX2MY2` and `SUMX2PY2` skip blank/text pairs and count
logicals as 1/0. `SUMXMY2` uses editor numeric-text coercion before squaring differences.

The live `PROB`, `TREND`, `GROWTH`, `LINEST` and `LOGEST` profiles below need loss permission.

| Functions | Sample and error rules |
| --- | --- |
| `CORREL`, `PEARSON`, `COVAR`, `SLOPE`, `INTERCEPT`, `RSQ`, `FORECAST`, `STEYX` | Correlation, population covariance and regression with matching dimensions. `FORECAST` needs a scalar prediction. Live depreciation slices give `#VALUE!` for empty samples or fewer than three `STEYX` pairs. |
| `PROB` | Complete Calc worksheet formula over two explicit editable local columns of equal height. Inclusive bounds are local cells or numeric literals. Reversed bounds are ordered. Omit the upper bound for an exact match. Calc’s invalid range-entry `Err:502` becomes Excel `#VALUE!`. Near-limit sums depend on editor arithmetic. |
| `TREND`, `GROWTH` | One native prediction from a local cell or number over two equal-height local columns, or an authored array over direct local ranges. Each observation gives one result. One predictor accepts independent prediction row/column orientation and uses `1..n` if omitted. Multiple predictors need a training rectangle matching response length and a prediction rectangle with the same predictor count (up to 64). Omitted prediction points reuse the training predictor and extent. Intercept is omitted or a logical literal. Singular fits can differ. Excel can give `#VALUE!` for logical/error inputs and keeps `#REF!` for deleted training or prediction ranges. On reopening ODS, Calc can give `Err:502` for deleted training or cross-axis/multipredictor prediction ranges and `Err:504` for deleted training in a vector fit. |
| `LINEST`, `LOGEST` | Authored coefficient row or exact five-row statistics block with `TRUE()`. Up to 64 slopes or exponential bases in reverse predictor order, then the constant. A direct local response row/column and predictor rectangle match observation counts on that axis. Omitted/empty predictor uses `1..n`. Intercept accepts logical literals and defaults to `TRUE()`. Fit and deleted-range errors vary by editor. |
| `TTEST`, `COM.MICROSOFT.T.TEST` | One- or two-tailed paired, pooled or Welch tests with approximate floor for scalar selectors. Unpaired shapes may differ. Matching paired ranges skip pairs with a missing member, including partner errors. |
| `FTEST`, `COM.MICROSOFT.F.TEST` | Two-tailed equal-variance test over independently shaped rectangles. Each sample needs ≥2 values and positive variance, or `#VALUE!`. Subnormal variances survive, and variance overflow gives `#NUM!`. |
| `LEGACY.CHITEST`, `COM.MICROSOFT.CHISQ.TEST` | Right-tail test over matching actual/expected rectangles. Shape sets degrees of freedom. Skip pairs with a blank member. Text gives `#VALUE!`, zero expected gives `#DIV/0!`, and logicals count as 1/0. Handles subnormal squared differences and expected literals. Finite statistics give zero on probability underflow. |
| `ZTEST`, `COM.MICROSOFT.Z.TEST` | One-sided upper tail, ≥2 numbers counting every union occurrence. Omitted population deviation uses the positive sample estimate. Empty/nonpositive supplied deviation gives `#VALUE!`. Direct and absolute named spans follow sheet insertion/removal. Excel needs three-dimensional `HSTACK`. |

T, F and Z tests skip text and blanks and count logicals as 1/0. Z tests preserve
mean and variance for wide values, small upper-tail probabilities and cancellation
remainders with small supplied deviations. Array or formula limits can change
rounding. Excel rounds subnormal worksheet values to zero.

### Calendar and duration formulas

Clock/calendar extraction and `DATE` use live scalars once with `LET`
(Excel 2021, Microsoft 365 or equivalent). Multi-cell and whole-axis
operands require loss permission. Blanks supply zero and logicals 1/0.
Empty text and errors propagate. Text parsing follows editor locale.

Calendar formulas use epoch 1899-12-30 and Gregorian years 1–9999 within
the bounds below. Other epochs require omission. Truncation is toward
zero. `DAYS` and extraction need the default null year. `DATEDIF`,
`DAYS360`, `YEARFRAC`, business days, month shifts and Calc add-ins
except `EASTERSUNDAY` need it for possible text. See the
[calendar dependency guard](#calendar-and-number-formats) for early dates.

| Function | Mapping and bounds |
| --- | --- |
| `TIME(hours;minutes;seconds)` | `hours/24 + minutes/1440 + seconds/86400` without wrapping or truncating fractional, negative or multi-day inputs. |
| `HOUR(value)` | Hours 0–23 from the fractional day, including negative and multi-day serials. ISO fractional seconds stay within the hour. |
| `MINUTE`, `SECOND` | ODF nearest-second rounding with ties away from zero. Results 0–59 preserve ISO field precision and support large serials. |
| `DATE(year;month;day)` | Truncates fields and rolls months and days across years. Outside 1582-10-15–9999-12-31 gives `#VALUE!`. Years 0–99 use window 1930–2029 or an explicit positive null year through 9999. |
| `TODAY()`, `NOW()` | Live local date or date and time. |
| Calc `EASTERSUNDAY(year)`, `ORG.OPENOFFICE.EASTERSUNDAY(year)` | Gregorian Easter for 1583–9956. Calc applies integer coercion and the saved null-year window to 0–99. Excel returns negative results numerically. Date formatting cannot display them. |
| `DAYS(end;start)` | Subtracts fractional scalar serials. Text follows Gregorian `DATEVALUE` rules even with a numeric operand. Calc can retain text time fractions. |
| `DATEDIF(start;end;unit)` | Floors serials. Units `d`, `m`, `y`, `md`, `ym`, `yd` ignore case. Gregorian anniversaries roll excess days into the next month. Day counts accept signed 32-bit serials. Reversed dates give `#VALUE!`. |
| `DAYS360(start;end;method)` | Truncates Gregorian serials for 30-day months. Omitted or false uses directional U.S. counting with its starting February month-end rule. True uses European counting and caps both days at 30. |
| Calc `ORG.OPENOFFICE.WEEKS`, `ORG.OPENOFFICE.MONTHS`, `ORG.OPENOFFICE.YEARS` | Truncate scalar start, end and mode. Mode 0 gives signed elapsed whole units. Mode 1 counts Monday, month or year boundaries. Months and years use Gregorian dates. Weeks uses bounded signed 32-bit arithmetic. |
| Calc `ORG.OPENOFFICE.DAYSINMONTH`, `ORG.OPENOFFICE.DAYSINYEAR`, `ORG.OPENOFFICE.WEEKSINYEAR`, `ORG.OPENOFFICE.ISLEAPYEAR` | Truncate one Gregorian serial. Return days in its month or year, ISO weeks in its Gregorian year or a 1/0 leap-year flag. |
| `YEARFRAC(start;end;basis)` | Positive Gregorian interval in either order. Default basis 0 uses U.S. 30/360 with February month-end rules. Bases 1–4 use actual/actual, actual/360, actual/365 and European 30/360. Calc actual/actual uses 366 within one leap year. |
| `NETWORKDAYS(start;end;holidays;workdays)` | Floors Gregorian serials, counts inclusively and negates reversed intervals. |
| `WORKDAY(start;offset;holidays;workdays)` | Truncates start, offset and holidays. Counts signed workdays from the next day. Zero keeps the start. Gregorian start and result. |
| `EDATE(start;months)`, `EOMONTH(start;months)` | Truncate both operands. `EDATE` clips the day to the destination month. `EOMONTH` returns its last day. Gregorian start and result. |
| `YEAR`, `MONTH`, `DAY` | Gregorian components of the floored serial in `DATE`'s result range. Negative serials survive without a fictitious 1900 leap day. |
| `WEEKDAY(date;type)` | Types 1–3 and 11–17. Default 1 counts Sunday as 1. Empty or invalid gives `#VALUE!`. |
| `WEEKNUM(date;mode)` | Modes 1, 2, 11–17, 21 and 150. Default or empty uses 1. Invalid gives `#VALUE!`. Conventional week 1 contains January 1 and counts can reach 54. |
| `ISOWEEKNUM(date)` | ISO weeks, as in `WEEKNUM` modes 21 and 150. |

Calc add-ins accept serials and unzoned ISO dates/timestamps. Other text
uses editor coercion. Date-difference modes accept logicals.

`NETWORKDAYS` and `WORKDAY` default to Saturday/Sunday weekends and
accept seven Sunday-first numeric/logical flags in a constant array,
row or column. Holiday scalars, arrays and explicit ranges are supported.
Ranges skip blanks/text, though Calc can count numeric text in ODS
`WORKDAY`. `COM.MICROSOFT` aliases `NETWORKDAYS.INTL` and
`WORKDAY.INTL` take a live weekend code or Monday-first mask before
holidays. `WORKDAY.INTL` floors start, offset and holidays. Alias holiday
arrays accept numeric text, ISO dates/timestamps and empty strings.
Locale-dependent date text requires loss permission.

Complete Calc `NETWORKDAYS`/`NETWORKDAYS.INTL`/`WORKDAY.INTL` use
a single-cell array with an explicit multi-cell holiday column or one fixed
by an unshadowed workbook name. Applicable bounds, offset and weekend
inputs must be local cells.

Extraction keeps midnight precision and whole-hour rollover for ISO
dates/timestamps with space or `T`. Numeric text keeps its serial.
Week functions floor serials even at extreme values and truncate modes.
ISO years 0001–9999 use Gregorian rules. Year ends, mode 150 and extreme
serials can vary by editor.

Eligible date and day-count operands stay live together within formula limits.
Scalar-predicate `IF` evaluates only the selected arm. Calc can import empty text
as blank or reject nested `LET`.

### Criteria and lookup formulas

**Matching.** Text criteria and lookup keys compare whole cells without case.
Logicals convert to `TRUE`/`FALSE`. Numeric text and Unicode folds (e.g. `ß` to `ss`)
vary by editor.

| ODF mode | Criteria and keys |
| --- | --- |
| Default regex | Escaped punctuation is literal. Criteria with regex operators require loss permission. Regex lookups skip blanks and need Microsoft 365 and an authored pattern or choice. Unsupported ICU syntax and editable arbitrary patterns need loss permission. |
| Literal | Literal punctuation. |
| Wildcard | Editable `*`, `?`, `~*`, `~?` and `~~`. Active criteria need Microsoft 365 or equivalent `REGEXTEST`. |

**Conditional aggregates.** Direct ranges support numeric and logical
literals, numeric comparisons, empty strings and whole-cell text
equality/inequality. Names and validation helpers need fixed sheets/axes.
Single-cell arrays distinguish numbers, text, logicals, blanks and errors.

`SUMIF` and `AVERAGEIF` reuse criteria when values are omitted. An explicit
value reference projects criteria geometry from its top-left, clipped to
the grid. Standalone literal `COUNTIF` on a bounded direct local area
returns zero for no match and `#REF!` on deletion within formula limits.

`COUNTIFS`, `SUMIFS`, `AVERAGEIFS`, `COM.MICROSOFT.MINIFS` and
`COM.MICROSOFT.MAXIFS` AND up to 127 equal-shaped pairs. Literal averages
and extrema skip blanks/text and propagate selected errors. Averages skip
logicals (Calc can count them), giving `#DIV/0!` with no numbers. Extrema
count logicals as 1/0 and give zero with neither numbers nor logicals.

**Live numeric criteria.** Bare `N(cell)` matches numbers and logicals.
Ordered criteria join `"<"`, `"<="`, `">"` or `">="` to `N(cell)`.
Blank/text thresholds become zero. Orders follow Calc's rendered
precision through its last finite scientific decade and approximate
outside exact integers below 2^53. Excel can flush subnormals.

Standalone Calc bare `COUNTIF` uses a direct multi-cell area, skips
blanks/text/range errors and allows a foreign threshold or area. Threshold
errors precede deleted-area/sheet `#REF!`. Unsupported uses keep caches.
With loss permission, `"="&N(cell)` over a local area also matches text
using the editor decimal separator. The threshold must be an exact integer
with magnitude <2^53 or the binary value of a multiple of 0.01 with
magnitude <10^12. Other thresholds give `#N/A`.

Ordered `COUNTIF` and `SUMIF` support direct columns, with equal-height
values for `SUMIF`. The following live profiles require loss permission.
Direct areas stay on one sheet, local references are unqualified, and
aligned areas have equal shape.

| Criterion | Eligible areas and thresholds |
| --- | --- |
| Bare `SUMIF` / `AVERAGEIF` | Direct local multi-cell criteria and threshold on any sheet. Omit values or project a direct value anchor/range. |
| Ordered `SUMIF` / `AVERAGEIF` | Omitted values use one direct row or rectangle. Explicit values use top-left projection from direct references. Area and threshold can be foreign. |
| Ordered `COUNTIF` | Direct row or rectangle of 2–1,048,576 cells. Area and threshold can be foreign. Threshold errors precede deleted-area `#REF!`. |
| One ordered | `SUMIFS`, `AVERAGEIFS`, `MINIFS` and `MAXIFS` with equal-height direct local columns. |
| Two ordered | All five multiple-criteria functions with aligned direct local multi-cell areas. Standalone value reductions also allow areas and thresholds on any sheet. `COUNTIFS` allows foreign areas with at least one foreign threshold. |
| Three ordered, or one/two ordered plus numeric literal | All five with aligned direct multi-cell areas and thresholds on any sheet. Literal in any position. |
| Ordered singletons | Two or three ordered thresholds on local one-cell ranges with explicit identical relative endpoints. Two ordered `COUNTIFS`, `MINIFS` and `MAXIFS` also allow such ranges on any sheet. |
| Two bare or bare plus ordered | All five standalone Calc functions with aligned direct local multi-cell areas and direct threshold cells on any sheet. Mixed order works with areas on any sheet. Two bare thresholds allow foreign `COUNTIFS` criteria areas or a foreign `SUMIFS`/`AVERAGEIFS` value area with local criteria. |

With one or two live ordered thresholds, all five functions support one Calc partial-cell
blank or occupied test over bounded direct multi-cell areas. `""` and `"="` match physical blanks.
`"<>"`, all-star wildcards and `(?s).*` match occupied cells, including formula-empty text.

Single-cell matrices accept case-sensitive regex substrings such as `(?-i:cat)`
over `IF(ISTEXT(range);range;"")`, with identical references and bounded direct areas.
`COUNTIF` and the five multiple-criteria functions accept this test alone.
The multiple-criteria functions also accept it with one or two live ordered thresholds.
Differing anchors on a one-cell text range stay live, so a copy can change the range's dimensions. Behind a one-cell text projection, criteria and selected values
can use bare cell references or explicit one-cell ranges with differing endpoint anchors.
A bare text projection gives Calc's invalid-range error or Excel's `#VALUE!` when the cell is
blank or nontext, unless a later ordered threshold supplies an error. If a later criteria
range is deleted while the bare cell is nontext, Calc can report a reference error before
reopening while Excel uses `#VALUE!`. Empty text from a formula counts as text. Multi-cell text
projections require multi-cell companion ranges. Unequal areas recover when
row and column counts align. Regex bodies use
1–32 ASCII letters, digits, spaces, hyphens or underscores. Use `^` or `\A` for the
start and `\z` for the absolute end, inside or around the case-sensitive group.
Patterns ending in `$` keep cached results because Calc can match before a final line break.
Wildcard mode accepts literal substrings between stars, such as `*20~**`, with at least one ASCII digit and at most 32 characters after
decoding `~*`, `~?` and `~~`. Spaces, hyphens and underscores are allowed. Other
partial-cell criteria keep caches.

With one or two ordered thresholds, quoted integers or percentages allow signs, leading zeros
and up to 15 ASCII digits, with a trailing `%` for percentages. Numbers and logicals compare
numerically. Text matches the authored spelling in all whole-cell modes. Other quoted numeric
spellings use caches. Direct `NUMBERVALUE` compares numerically with distinct literal `.` and `,`
separators and a signed decimal of up to 15 ASCII digits. Grouped integers and decimals
use three-digit groups after the leading one to three digits. With a numeric or qualified
quoted literal and one or two ordered thresholds, unequal bounded direct multi-cell areas recover
when they align, including wildcard edits and sheet renames in Excel.
Excel can narrow a partially deleted row reference that Calc retains. Excel returns
`#VALUE!` when the remaining ranges have different dimensions.

Live Calc reductions skip blanks and text and count logicals as 1/0. Separate value
areas propagate the first selected error in column order, even after shrinking to a row.
Sums and averages limit accumulated rounding. No match gives zero for sums and extrema or `#DIV/0!`
for averages. Single-criterion and aligned reductions give `#VALUE!` above 1,048,576
positions per area.

Sums, averages and extrema check thresholds before their missing ranges,
in reverse criteria order. One ordered threshold error precedes unequal
ranges. With three ordered criteria, unequal sizes in the last two ranges
precede the first threshold error. XLSX uses `#VALUE!` for unequal ranges
(Calc `Err:502`) and `#REF!` for deletion. Calc can reopen deleted ordered
criteria or wildcard `SUMIF` as `Err:504`. Generated size/nesting limits apply.

Whole-cell wildcard `COUNTIF`/`SUMIF` take one editable local criterion
and bounded matching local areas with loss permission. Editor matching
and coercion apply, and deletion gives `#REF!`. Other dynamic criteria,
locale coercion, unqualified tildes, ordered text and 3-D ranges also
need loss permission.

**Database functions.** `DSUM`, `DCOUNT`, `DCOUNTA`, `DAVERAGE`,
`DMIN`, `DMAX`, `DPRODUCT`, `DGET`, `DVAR`, `DVARP`,
`DSTDEV` and `DSTDEVP` accept live database/criteria rectangles in
literal or wildcard mode and field index/header. Up to 16,384 conditions
AND within rows and OR across populated rows, including insertions.
Headers alone and empty conditions match all.

Areas accept fixed workbook and local names, aliases, database names,
and inline or named `OFFSET`, `IF` (including `NA()`),
`CHOOSE` and `INDEX`. `INDEX` takes a scalar position in same-sheet
areas. Named `CHOOSE` and `INDEX` can read very hidden sheets.

Caller-relative selectors accept `NORMDIST`, `NORMINV`,
`LEGACY.NORMSDIST`, `LEGACY.NORMSINV`, `LOGNORMDIST`, `LOGINV`,
`EXPONDIST`, `WEIBULL`, `PHI`, `GAUSS`, `ERF`, `ERFC`,
`STANDARDIZE`, `MOD`, `POWER`, `^`, `SQRT`, `LN`, `LOG10`,
`LOG`, `ASIN`, `ACOS`, `EXP`, producer aliases and supported native
scalars. Scalar `IF` supports six comparisons of results, cells or numbers
and case-sensitive cell equality/inequality. `AND`, `OR` and `NOT`
accept numeric predicates. `AND`/`OR` also accept direct cells. `IFNA`
catches `#N/A` in selectors and predicates. Positions outside the grid
give reference errors.

| Function | Sample and results |
| --- | --- |
| Numeric reductions | Numbers, logicals as 1/0 and selected errors. Empty numeric/logical results give `#DIV/0!` for average, variance and deviation, zero for sums, products and extrema. Sample variance/deviation need two values. Excel flushes subnormals. |
| `DCOUNT`, `DCOUNTA` | Omitted, rounded-zero index or identical database rectangle (including aliases) counts matches. Other multi-cell named fields give an argument error. `DCOUNTA` counts all nonblank cells, including formula-empty text. |
| `DGET` | One field, including text, logicals and errors, also in names. No match or selected physical blank gives `#VALUE!`. Multiple matches give `#NUM!` even with blanks. |

Recalculation needs current array functions. Named complex `OFFSET` and
short local addresses can fit formula limits. Regex requires loss permission.
Calc can lose empty text or embedded LF on import, changing matches.

**Lookups.** Bounded areas accept absolute names, qualified local names
and local shadowing. Numbers and logicals share a match class. Exact text
keys accept literals, references and simple number/Boolean strings.
Case and formatted text vary by editor.

| Lookup | Operands and behavior |
| --- | --- |
| Exact `MATCH`, `VLOOKUP`, `HLOOKUP` | Use `0`, `FALSE()` or empty final slot over bounded rectangles. Edited `MATCH` needs a row, column or cell. Literal/wildcard modes allow live scalar keys and fixed singleton names. Text searches entered text of nonblank cells, including numbers/errors. |
| Legacy sorted and modes | Sorted numeric ranges accept scalar number and logical keys, including `N(A1)`. `MATCH` truncates mode, with 1/default ascending and −1 descending. `VLOOKUP`/`HLOOKUP` use ascending for `TRUE()`, nonzero numeric literals or default. Numeric/logical keys accept mode cells, fixed singleton names and scalar expressions, including numeric/Boolean text. Result indexes floor scalar values using editor coercion. Multi-cell indexes require loss permission. |
| `LOOKUP` | Numeric/logical scalar searches ascending first column of square/tall tables or first row of wide tables. Omitted values use the opposite edge. Empty third argument gives one zero. Explicit vectors can extend within the sheet, named vectors follow edits via volatile `OFFSET`, and direct text gives `#VALUE!` in `SUM`. |
| `COM.MICROSOFT.XMATCH` / `COM.MICROSOFT.XLOOKUP` | Scalar keys, bounded vectors and fixed singleton key/fallback names. Exact, nearest, wildcard and regex in either direction, plus sorted binary exact/nearest. Blank key searches empty text, omitted `XLOOKUP` key searches blanks. Error key cells in `XLOOKUP` use zero to choose the key error or fallback. |
| Live first/last exact | Loss permission. Complete Calc `XMATCH` and `XLOOKUP` take `IF(local cell,1,-1)` or its reverse, direct local key/fallback and equal-length local vectors on the same axis. Mode errors precede reference/key errors. XLSX gives `#REF!` for removal and `#VALUE!` for invalid direction text or unequal ranges. Calc can give `Err:509` after removal and `Err:504` after reopen. |
| `XLOOKUP` arrays | Authored results match bounded search axis (single cell uses vertical). Multiple values convert logicals to numbers. Numeric reduction keys can run repeatedly. |

Nearest linear matching uses the key class and a later physical blank can
win. Binary search skips blanks and may scan, with editor collation.
Calc 26.8 can miss keys or exceed bounds in horizontal binary search.
Unmapped computed keys use native exact/nearest behavior.
`VLOOKUP`/`HLOOKUP` return logicals as numbers. Selected blanks can look
like empty text in Excel standalone results or conditional branches.
Type checks and arithmetic still distinguish the two.

Calc-locale sorted text in legacy lookups, whole axes, 3-D areas, named
lookup definitions and unqualified literal criteria require loss permission.
So do single-cell or cross-sheet-edge `LOOKUP` extensions, where Calc and
OpenFormula disagree.

**Text positions.** `LEN`, `LEFT`, `RIGHT`, `MID`, `REPLACE`,
`FIND` and `SEARCH` request Excel Compatibility Version 2 to count
supplementary characters once. Older Excel can count them twice.

| Function | Live profiles and limits |
| --- | --- |
| `SEARCH` | Needle, subject and optional start. Literal mode escapes live wildcards, wildcard mode uses criteria tokens, and regex accepts literals or whole `\Q…\E` quotations. Other regex requires loss permission. Direct-cell literal and wildcard calls check start, subject then needle. Start accepts logical text. |
| Direct-cell `SEARCH` | Explicit UTF-16 start, character result even after Calc resave. In wildcard mode an intact supplementary pair is one character and an interior start leaves one matchable unit. Needs Microsoft 365 `LET`, `SEQUENCE`, `MAP` and `SCAN`, plus `REGEXREPLACE`/`REGEXTEST`/`REGEXEXTRACT` for supplementary wildcards. Whole-cell `IFERROR(SEARCH(...), number)` and `ISNUMBER(SEARCH(...))` retain literal/wildcard behavior with a cell or nonempty literal needle. Calc can differ around LF after import, and Excel can miss multi-character folds. |
| `FIND` | One-based case-sensitive, pointwise in authored arrays. Empty needle gives `#VALUE!` and logical text becomes `1`/`0`. Scalar cells/literals take explicit UTF-16 starts and return character positions. Omitted start or literal truncating to one keeps width-two positions after compatibility flag loss via `LET`/`SEQUENCE`. Whole-cell `IFERROR` accepts two direct cells with omitted or direct-cell start and a numeric literal fallback. |

Empty or BMP-only subjects, patterns beyond 4,679 Excel `LEN` units and
generated formulas beyond size or nesting limits use native `SEARCH`.

### Defined names and saved results

Names are case-insensitive within workbook or worksheet scope. Use letters, digits and underscores
up to 255 characters and avoid native references and reserved names. Duplicates in one scope fail.
Unprefixed expressions use OpenFormula with an optional leading `=`. Worksheet formulas, aliases
and validation lists can resolve declared Calc names that resemble coordinates outside the Excel
grid, such as `RowSourceStep001`. Valid cell addresses remain reserved.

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

Whole-cell links keep URI, cell, range and name targets, titles, labels, supported
formatting and numeric or formula values. Relative URIs rebase to the outer document.
Targets stay unopened. Valid unnested anchors can omit the simple-link type. Repeats
share ranges within the 65,530-record sheet limit. Lossy conversion uses the first
usable target for partial or differing anchors and keeps labels for unmapped targets,
including package-member links, self-queries and XML base overrides.

### Pictures

| Aspect | Support and limits |
| --- | --- |
| Bytes | Preserves manifest PNG, JPEG and SVG, including recognized unreferenced members. First supported alternative wins. Office 2019+ SVG binding uses the first later PNG or JPEG fallback. Older editors can omit SVG-only pictures. Rejects missing members, malformed containers and unsafe SVG roots without pixel decoding or resource resolution. |
| Placement | Absolute sheet anchors or one or two cell anchors. Endpoints override extents. Repeats shift relative axes and get unique IDs. Stack ties follow source order. Names, alt text and inherited mirrors survive. Lossy fallback for missing geometry uses raster size and aspect ratio or omits SVG-only frames. |
| Opacity and crops | Inherited alpha supports resets and 0–100% in 0.001% steps. PNG and JPEG with physical density and no EXIF keep signed crop insets to 0.001% of source size. `fo:clip="auto"` resets crops. Empty crops fail. Loss permission allows dropping crops with SVG, EXIF or missing density. |
| Transforms | Fixed absolute LTR pictures keep ordered translations and rotations. Other anchors, grouping, scaling and shear require loss permission. |
| Color | Defaults use standard mode, 100% gamma, zero adjustments and no inversion. Editable brightness and contrast require fixed, opaque, ungrouped sheet watermarks, opaque 8-bit RGB PNG and a direct automatic style without parents, conflicting effects, ancillary chunks, interlace, crop or transform. Other active adjustments, external images, unsupported objects and picture links require loss permission. |

### Shapes and groups

Groups with positive extents retain nesting, order, geometry and metadata
under one sheet, fixed-cell or resizing-cell anchor. Empty or collapsed
groups, group effects and independent child anchors require loss permission.
With loss permission, Calc's `drawooo:display="none"` preserves fixed
top-level groups, direct rectangular members and fixed ungrouped rectangles
as hidden and editable. Showing a group leaves separately hidden members
hidden. Ungrouped rectangles stay nonprinting, although a Calc
visibility edit and resave can lose that flag. Screen-only and printer-only
shapes also require loss permission.

**Geometry and paint**

| Profile | Support and limits |
| --- | --- |
| Rectangles, circles, ellipses, lines | Plain or circular-corner rectangles and editable center/radius or bounds. Bounds round to EMUs and allow zero size and negative positions. Shapes share picture anchors and repeats. Solid/absent paint keeps RGB, opacity and width. Unqualified default paint and elliptical corners require loss permission. Excel keeps editable corner guides. Calc can render them differently. |
| Fixed unlabeled Calc shapes | Sheet-anchored diamonds, right triangles and upright centered isosceles triangles keep native contours, text areas and connection sites. Right triangles keep either flip. Calc can lose a vertically flipped shape moved above or left of the sheet. Custom contours, adjustments, labels, attached connectors and other mirroring are outside the profile. |
| Rotation | LTR fixed unlabeled rectangles or full noncircular ellipses keep rotation then translation up to 45° counterclockwise or below 45° clockwise. Other angles and skew require loss permission. Calc can lose rotated shapes moved above the sheet on resave. |
| Gradients | Fixed plain rectangles and unlabeled full fixed ellipses keep editable two-color linear gradients with matching Calc drawing and insertion paint, with loss permission. Rectangle flat fill borders below 100% in whole percents set the first stop. Independent border, named palette and reusable insertion paint are omitted with warnings. |
| Open arcs, chords, sectors | Two angles in degrees, grads or radians. Equal means zero sweep. Missing angles omit shape and label with loss permission. Known collapsed bounds or distinct ends collapsing at 1/60000° fail with `UnsupportedInput`. Guides survive unequal resizing. |
| Polygons, polylines, paths | Editable view-box scaling. SVG paths take absolute or relative moves, lines, cubic and quadratic curves, smooth reflection and closure. Unrepresentable precision fails. Untransformed standalone worksheet paths with absolute anchors can join cardinal points with one or two positive-radii axis-aligned elliptical arcs, lines and a final close. One contour needs a tight view box and explicit no fill if open. Signed sweeps and following lines stay native on movement and resizing. Calc keeps tail-point and radius edits for qualified two-arc paths. |
| Regular polygons and stars | Corner count, concavity and signed sharpness on a 2^30-unit axis grid. Round, bevel and miter joins and butt, round and square caps inherit. Miter limit 4 and viewport dimensions up to 2,147,483,647. Degenerate models, deprecated or unspecified joins and omitted zero-view-box paths require loss permission. |

Other elliptical path arcs, mixed open/closed filled paths, empty paths and
path groups are unsupported.

**Labels and text boxes**

Labels keep styled paragraphs, script fonts, spaces, tabs, breaks, alignment
and insets. Boxes share shape anchors, paint and shadows and need fixed
dimensions or cell endpoints. Fixed opaque ungrouped rectangles can keep
native fill-dependent label color with loss permission. Explicit RGB stays
fixed. Calc can fix automatic color on resave.

| Text setting | Editable range and limits |
| --- | --- |
| Wrapping | `fo:wrap-option` inherits and resets, including empty shapes. Graphic and paragraph `style:punctuation-wrap` includes empty insertion. It requires loss permission in cells, notes and print stories. Calc can drop wrapping on save. |
| Flow | Horizontal LTR/RTL, Asian vertical (`tb-rl`/`tb`, `tb-lr`) and sideways. Paragraph direction controls start/end. `page` follows shape or anchor. Uniform vertical paragraphs can orient the body. Mixed and editing-time automatic directions require loss permission. Unsupported flow elsewhere is diagnosed. Calc can misrender Mongolian or lose horizontal column direction. |
| Tabs | Up to 32 left, center or right stops, with inheritance and resets. Fixed sheet-anchored boxes accept positive physical intervals on direct Calc automatic paragraphs, including two-paragraph boxes with both intervals explicit. Character alignment, leaders and other intervals require loss permission. Editors can differ after the last stop. |
| Language | Latin, East Asian and complex languages inherit with span overrides, and empty insertion keeps one. Conflicting insertion languages or languages in cells, notes and print stories require loss permission. |
| Height and kerning | Automatic height uses font metrics. Horizontal LTR boxes keep direct fixed spacing to 0.01 pt, whole percentages and normal resets. Minimum, additive and font-independent spacing require loss permission. Excel applies explicit kerning and resets. Calc can ignore them on import. |
| Letter spacing | Physical spacing and `normal` in direct spans and plain paragraphs of dimensioned, ungrouped sheet-anchored boxes with exclusive automatic label styles. Other tracking, drawing/insertion styles and automatic inter-script spacing require loss permission. |
| Paragraph geometry | Exclusive direct automatic styles on fixed ungrouped horizontal LTR boxes keep physical left margins separate from insets, plus first-line/hanging indents starting inside the body with positive left margins. Before/after spacing keeps 0.01 pt. Calc uses the larger adjoining margin. Positive right margins and first-line indents at zero left margin can be lost on resave and need loss permission. |

Solid single/double underlines keep fixed paint and local text-color resets.
Bold single lines also work with an exclusive direct automatic span with
its own color selector in an ungrouped box, a fixed ordinary box with
matching automatic graphic/insertion styles (including explicit ordinary
paragraph overrides), or a named graphic style with fixed RGB or
text-following paint and one exclusive automatic child on fixed plain
labels. A separate color selector without type uses one line in direct
automatic spans/paragraphs or child graphic styles. Other untyped overrides
of inherited double lines can require loss permission. Other automatic
text color becomes fixed with a warning. Links and unsupported layout or
paint effects require loss permission.

With loss permission, fixed-width ungrouped sheet-anchored boxes with one
wrapping LTR paragraph and no size bounds retain automatic height and can
shrink below the saved minimum. Other growth settings keep saved size.
Linked boxes, nested lists or tables, and size constraints require loss
permission. Calc can lose box flags and empty insertion defaults.

A fixed ordinary worksheet box with an exclusive automatic graphic style
keeps its decorative flag. False keeps titles and descriptions. True with
alternatives requires loss permission. Excel clears alternatives when
marking the shape decorative.

**Connectors and shadows**

Connectors retain straight lines, orthogonal routes of two to five segments,
and one to four open cubics fitting a DrawingML preset. Tolerances are
0.01 mm at bends and 0.02 mm per axis at cubic controls. Attachments use
matching side midpoints on ordinary same-sheet rectangles. With loss
permission, one other open cubic stays an editable freeform without routing
or attachments, and an unresolved attachment keeps the saved route. Other
routes warn and are omitted. Excel can recompute bends. Calc can drop links
or drawings.

Shape, picture and note shadows inherit visibility, RGB, opacity and signed
physical offsets. Visible shadows need color and both offsets. Hidden
shadows omit inactive parameters. DrawingML uses EMUs and 1/60000 degree.
Resizing keeps the physical offset. Blur is unsupported.

### Charts

Inline and manifest-declared charts link series names and values across
sheets. Hidden cells plot by default. Errors stay in cells.

Automatic worksheet OHLC charts need four live series and no legend.
Text or linked date categories, labels and opaque rise/fall/high-low paint
stay editable. A volume overlay uses one left-axis column and fixed bounds
on the right linear price axis. Calc can switch to a category axis after
rebinding. High-low-close, local stock data, other overlays, automatic
overlay price scales and legends require loss permission.

Manifest-declared bars, columns, automatic lines, areas, scatter, bubble,
radar and clockwise single-series pies and doughnuts can use chart-local
tables with text labels, General numbers and dotted ranges such as
`local-table.A2:.A4`. Row tables place categories across the top and the
series name at each row start. Editors choose displayed orientation.
Automatic clockwise doughnuts without legends also accept two column rings,
first series outside.

| Chart-local plot | Data and formatting limits |
| --- | --- |
| Bars and columns | Automatic horizontal, row-oriented or stacked. Sparse column clusters need explicit gaps, and stacks need explicit zero. |
| Scatter | Automatic unlinked axes, editable names and independent X/Y literals in rows or columns, with one complete pair. Gaps, zeros and spans retain missing coordinates, including markers. Generated headings stay implicit. Axes accept General or default/en-US fixed decimals and percentages with one required integer digit. en-US/de-DE grouping needs a fractional digit. Opaque lines and marker-only series keep native markers with loss permission. |
| Lines | Opaque strokes. Unstacked gaps, spans and zeros. Unmarked stacks need explicit zero and keep blanks and all-zero categories. Unlinked axes accept General or default/en-US/en-GB with one required integer digit. Unstacked en-US/de-DE grouping needs a fractional digit. All-optional fractional digits and French/German percent with a required fractional digit need loss permission for separators. Solid and qualified dashed series retain native markers with loss permission. |
| Radar | Complete column categories. Automatic unmarked or filled plots retain qualified opaque paint. Automatic lines and marker-only plots accept equal square or diamond markers. Solid lines start with marker paint and remain independent. Calc recolors both on series edits and Excel can leave marker paint. |

With a value axis and at least four categories, two connected marked local radar series
can have independent or wholly blank values under explicit gaps. Zero mode plots blanks
at zero on an automatic or fixed zero-to-positive scale. Excel can save `#N/A` after array reassignment.
Calc can reverse spokes on resave, which requires loss permission.

Local percentage stacks need nonnegative data, automatic range, 20% ticks
and independent `0%` axis. Default and en-US formats work for bars, columns
and lines. Areas use the default. Chart-space `draw:stroke="none"` alone
removes the white background outline. Local bars, columns and automatic
unmarked lines retain solid RGB walls without outlines, including qualified
manual column clusters. Empty style sections qualify. The application
property keeps embedded chart generators. Other walls, floor paint, local
formulas or formatting, escape-like text, unqualified circular directions
or series counts, external workbooks, replacement images, 3-D and unlisted
content require loss permission.

#### Plot types and series

| Plot | Data and editable features |
| --- | --- |
| Bars and columns | Equal categories/values. Automatic orientation and cluster, stack or percent stack (percent takes precedence). Local gap 0–500% (default 100%) and overlap −100% to 100%. Blanks leave gaps. Negatives keep series paint (default light blue/black). Rectangular category levels need one value direction and equal counts. Automatic linked clusters with default spacing accept shared text or [date categories](#axes-and-layout), one series per overlapping independent scale, primary first. Layout and titles affect ticks. Authored side-by-side separation and other dual axes require loss permission. |
| Areas | Categories at ticks, solid paint and outline, overlap, stack or percent stack. Blanks default to zero, with gaps allowed for overlap. Local blanks and all-zero categories plot at zero. Local row stacks need `chart:treat-empty-cells="use-zero"`. Rotation, stack gaps and spanning blanks require loss permission. |
| Lines and XY scatter | Unequal lengths and unstacked gaps, spans or zeros. Lines can number categories and default to gaps. Scatter defaults to spans, numeric axes and separate X/Y ranges, with optional X reuse. Two linked scatter series on separate value axes can share X or use one X per Y independently. Automatic layout hides X. A visible forward linear X can have automatic or fixed bounds/major spacing. Forward base-10 log X requires fixed positive bounds and automatic spacing. |
| Linked lines | Automatic unstacked lines can use two value axes, primary first. See [shared categories and cubic splines](#axes-and-layout). Stacks need `chart:treat-empty-cells="use-zero"`. Lossy mapping converts other stack policies to zero and rotates lines to horizontal categories. |
| Columns with lines | Clustered or stacked columns then ordinary lines keep ranges, paint and markers. With [linked dates](#axes-and-layout), automatic clusters and straight lines use one value axis or one primary column and one secondary line on separate axes. Secondary scale, ticks, title and format stay independent. Both axes can share equal, one-direction rectangular category levels. Hierarchical stacks, horizontal plots, percent stacks and interleaving are omitted with loss permission. |
| Local columns with lines | Automatic clusters followed by lines keep editable column-oriented data, scales and formats. Solid or qualified dashed lines keep matching-fill square/diamond markers with editor outlines, including one point shape/size override with series paint per line. Explicit gaps preserve blank points or series. One rectangular dash can keep width-relative length and spacing with loss permission for shared preset edits. |
| Radar | Equal categories/values, solid outlines, fill/opacity, marker and point overrides, and independent directions. Blanks can leave gaps, plot as zero or span. Stacks and axis titles require loss permission. |
| 2-D bubbles | Equal X/Y/size ranges, with a point only when coordinates are present and size is positive. Series can reuse the first domains. Solid fills and outlines. Automatic local column tables allow independent ranges with at least one number each. Numeric blanks and nonpositive sizes remain editable. Titles use size columns. One of two local Y ranges may be wholly blank if its X/size are complete and the other series plots a point. Excel keeps blank slots on reopen and can save `#N/A` after Y array reassignment. Title-only labels can sit above or at bubble center. Other fields, captions, positions, paint, categories and blank policies require loss permission. |
| Pies and doughnuts | Optional categories and gaps. One value range per pie/ring, including `chart:circle` in `chart:ring`. Automatic holes are 10–90%, default one band rounded to whole percent. Smaller defaults require loss permission. Clockwise slices and ring direction choose the outside series. Degrees, gradians and radians accepted. Counterclockwise and fractional degrees require loss permission. Angles round to degrees, clockwise at a tie. |

Standalone local column stacks keep two or three editable nonnegative areas, with typed blanks
plotted at zero and at least one number. The shared scale can be automatic or have a fixed
nonnegative minimum and a greater maximum. Fixed scales need explicitly enabled labels, zero
crossings, and automatic or positive explicit major spacing. With a positive fixed lower bound
and explicit major spacing, loss permission writes the initial spacing as a fixed XLSX minor
interval. Later major edits in Excel keep that interval fixed. Automatic major spacing with a
minor divisor still omits this chart with loss permission.

Automatic area and line combinations keep live names and values and an independent straight line.

| Data and area series | Scale and blanks |
| --- | --- |
| Linked text categories, one overlapping area | Shared automatic linear axis or separate right line axis. Independent scales can be automatic or fixed with explicit major spacing. When both labeled axes have positive fixed lower bounds and no minor divisors, either or both can use automatic major spacing. One labeled fixed axis can also have a positive lower bound. Both fixed value axes can span zero when both have explicit value labels and major spacing, neither declares a minor divisor, and the category label setting is explicit. Each zero follows its own scale. Hidden labels on a visible forward category axis remain editable and can be shown at primary zero with default placement. The established crossings still apply to the positive-floor profiles. With both axes labeled, loss permission keeps the initial absolute minor spacing on eligible fixed axes, including when both have positive lower bounds. Excel keeps that spacing fixed after a major-interval edit. Calc can recalculate it. Explicit zero. |
| Linked categories, two or three stacked areas | Shared automatic linear range and ticks chosen by editor. Explicit zero. |
| Local columns, one overlapping area | Shared automatic. Editable typed numeric blanks plot at zero, including endpoints and categories blank in both series. At least one series needs a numeric value. |
| Local columns, two or three stacked areas | Shared automatic or fixed nonnegative bounds with automatic or explicit major spacing. Positive floors accept zero or in-range value crossings and interior whole-category crossings. Fixed major and zero crossings keep initial minor spacing with loss permission. Later major edits can change the ratio. Editable blanks, including all-blank series or endpoints, plot at zero. At least one number required. |

Replacing Calc's data table can duplicate an overlapping line as an area. Unsupported legends,
axes or annotations omit the plot with loss permission.

Cartesian strokes keep solid RGB, width, opacity and no stroke, with
default hairline/blue lines. Bars/columns also keep solid RGB fill, opacity
and no fill. Complex paints need loss permission. Local dashes use one
segment or two groups of one or two, with whole-percent lengths/gaps.
Rectangular presets default to flat caps. Either shape accepts square caps
or round caps for gaps over 198% of width. Shared presets become separate.

Line/scatter markers default to hidden. Plot, series and point styles
select named/automatic symbols, and points can hide or recolor. Markers
are independent of lines and inherit stroke color at 2–72 whole points.
Local symbols include square, diamond, circle, cross, plus, up-arrow and
horizontal bar. Equal sides use whole points or equivalent Calc hundredth
millimeters. Inherited-paint square, diamond and circle overrides preserve
index, glyph and size even across in-range repeats. Marker paint can lag or
stay fixed after series edits. Unequal sizes, rounding, other glyphs and
images require loss permission.

Series `chart:lines` overrides scatter flags and stroke visibility.
Default lines and unit-resolution splines use straight segments. Other
splines use native smoothing and steps become straight with loss permission,
which line visibility flags and series-local interpolation also need.

Circular series and point paint keep solid RGB, opacity, absolute outline
width and no fill/stroke. Points inherit omitted paint (including no fill)
and repeats keep indices. Automatic slices use theme colors. Offsets are
whole 0–100%, including zero overrides. Larger offsets or styled points
outside the series need loss permission. Calc can display multi-ring
offsets on the outer ring.

#### Axes and layout

| Axis setting | Support and limits |
| --- | --- |
| Scales and crossings | Cartesian direction and start/end/numeric crossings. Editors can clip crossings. Linear and base-10 log accept independent finite endpoints (including fractional percentages), with omitted bounds automatic. Loss permission for nonfinite or unordered endpoints, nonpositive log endpoints and numeric category scaling. |
| Formats | Local number, currency or percent formats, or worksheet-linked formats. Linked percent scales use the plot. |
| Labels | Near-axis or outside either perpendicular endpoint, including reversed axes. Hidden by default on bars/columns. `near-axis-other-side` uses the usual side and hidden labels drop alternate positions with loss permission. Hidden orientation survives. Whole turns normalize. ±90° round to 1/60000°, larger rotations fall back with loss permission. Stacked labels preserve direction and need loss permission for nonzero rotation. |
| Grids and ticks | Major/minor grids keep solid RGB, width, opacity and no stroke. Ticks can face in/out, cross or be absent. Scatter keeps both major grids. With loss permission dashes become solid and detached ticks move to the axis. Fixed-major linear axes resolve the Calc divisor to a fixed minor interval, which survives major edits. Divisors with automatic major or fixed category/log intervals use automatic spacing with loss permission. |
| Layout | Complete in-viewport manual rectangle or automatic layout, which ignores cached geometry and requires loss permission for partial/out-of-viewport rectangles. Inner `chart:coordinate-region` overrides outer `chart:plot-area`. Drawing anchors survive. |

Dual-scale linked lines and calendar plots share one equal-length category range and a hidden
mirror. Linked lines with independently visible category axes need loss permission.
Automatic linked column clusters and unstacked straight lines without trends keep source-linked
Calc dates over equal ranges. Cluster captions use worksheet or fixed date formats. Calc can
detach links on save while keeping ranges and formats.

Single-scale lines and clusters use automatic or positive whole day, month or year intervals.
Fixed intervals use matching units. Qualified single-scale lines and dual-scale clusters can fix either
bound to a whole default-calendar date from March 1900. Other bounds, units, category or
temporal formats and incompatible fixed-to-linked changes need loss permission.

Cubic lines keep a date axis with loss permission on one scale, with automatic bounds and minor
spacing. Major intervals use whole years or whole days or months with matching explicit base and
major units. Calc can clip crowded dates. Smoothing is approximate.

#### Legends

Plain legends have four docks. The table covers right or bottom docks with opaque solid RGB
paint. Outline width ranges from half an EMU before rounding through 22 inches. `none` disables paint.

| Data and plot | Legend paint | Layout and blanks |
| --- | --- | --- |
| Linked unstacked line | Fill, outline or both | Automatic or qualified manual |
| Linked clustered columns | Both | Automatic or qualified manual |
| Linked scatter, bubble, areas and horizontal bars (including stacks and percent stacks) | Both | Automatic |
| Linked stacked and percent-stacked lines | Both | Automatic, explicit zero |
| Linked filled, unmarked or marker-only radar | Both | Automatic, gaps and no point overrides |
| Local clustered columns, unstacked/row-stacked areas, single-series clockwise pie/doughnut or clustered columns with unmarked lines | Both | Automatic |

Standalone local column area stacks and automatic area and line combinations accept right or
wide-bottom legends. Right reverses stacked area bands. Wide bottom follows series order and
needs explicit expansion on linked stacks. Standalone local stacks reserve plot space.

Linked overlaps with shared automatic axes use plain legends. Standalone local stacks, linked
stacks, independently scaled overlaps and both local combinations accept one explicit point size
across scripts. Paint is absent or pairs solid fill at 1–100% opacity in whole percent with an
opaque solid outline. Conflicting expansion requires loss permission.

#### Labels, trendlines and error bars

- **Data labels** use native placement for linked values, categories, series names,
  legend keys and circular percentages. Series and points override visibility and
  plain-text separators. Value-only or percentage-only labels keep compatible local
  or linked formats, including point overrides. Labels showing both numbers use default formats,
  with loss permission for authored pictures. Plain captions replace automatic
  labels. Repeated and series captions become editable point text for the current
  range. Paired relative Calc offsets of −1 to 1 survive. Absolute positions, rich
  formatting and dynamic fields need loss permission.
- **Titles** on charts or Cartesian axes accept one plain paragraph or cell link.
  Calc can display the link as saved text alone. Multiple linked cells omit the
  title with loss permission. Styling and manual placement also need loss permission.
- **Trendlines** on scatter and unstacked lines, bars and columns keep editable
  linear, polynomial (degree 2–6), logarithmic, exponential, power and
  preceding-window moving averages where applicable. Periods are 2–255 and shorter
  than the series. Solid strokes, applicable forced intercepts, automatic equations
  and R² captions, and nonnegative scatter forecasts survive. Other averaging
  placements, custom or styled equations and legacy regression settings need loss
  permission.
- **Error bars** cover scatter X and Y and the value axis on unstacked lines, bars
  and columns. Each direction can use a worksheet vector of matching length. Fixed
  and percentage bars use one finite nonnegative magnitude for all enabled
  directions. Solid strokes and end caps stay editable. Standard deviation and
  standard error use the editor's statistic with loss permission. Asymmetric fixed
  values, variance, maximum-value margins and plot or series error settings also
  need loss permission.

### Notes

Notes retain authors, Unicode rich text, repeated attachments, geometry,
visibility, alignment and shadows. Authors over 65,535 Unicode characters
fail. Dates, initials, ranges, lists, links and unmapped effects or geometry
require loss permission. With multiple notes on one cell, only the first
survives.

| Feature | Support and limits |
| --- | --- |
| Outlines and shadows | Positive-width black solid stroke. Calc’s local opaque solid RGB stroke with a round or miter join also stays editable with loss permission under the join conditions below. When a Calc note meets the same stroke conditions and inherits a solid RGB color directly from its named `Note` style, the color is preserved as editable per-note paint with loss permission for the detached owner. Other colors use the Excel default with loss permission. Opacity has a separate diagnostic. Disabled outlines leave visibility and shadows independent. VML uses Cartesian points and Excel rounds shadow opacity to a 16-bit fraction. Calc can ignore shadows. |
| Joins and dashes | Existing notes using Calc's named `Note` style can keep local round/bevel/miter or inherited bevel/miter joins with loss permission. Require an unmirrored solid stroke, positive local width, explicit 100% opacity, flat or implicit caps, a local start-marker reset and no end marker, visible shadow or corner radius. Bevel and inherited joins require black stroke. Inherited 8:3 dash needs a positive-width black stroke and local start-marker reset. Inherited settings become per-note and stop following the owner. Excel saves `longDash`, which Calc reopens as solid. |
| Markers | Exclusive existing-note styles with solid black stroke support 0 mm with 2.10 mm block or 3.50 mm diamond, 0.35 mm with 2.10 mm block, and 0.80 mm with 2.40 mm block or 4.00 mm diamond. Blocks are uncentered, diamonds centered. Shared/default declarations, disabled markers and other shapes/widths require loss permission. Excel keeps edited lines after reopening. PDF print can omit markers. |
| Fills | Solid RGB and 0%, 25%, 50%, 75% or 100% opacity. Bound styles can inherit the graphic default RGB. Unbound notes use the Excel default, as do disabled fills or other opacities with loss permission. |
| Text layout | Top/center/bottom and one paragraph alignment, including justification. With loss permission, mixed horizontal alignment keeps the first, vertical justification uses the native setting, positive bound padding uses default insets, and fixed height/automatic width keep saved dimensions. Edits can grow height. |

With loss permission, a Calc note can keep its named Note owner's Western
face and size above 10 pt in a plain continuation after an explicit ASCII
Liberation Sans 10 pt prefix in the same paragraph. Continuations accept
precomposed Latin-1 and Latin Extended-A and a soft break inside a plain run.
A prefix with explicit automatic color allows inherited opaque RGB.
Explicit regular resets on the prefix allow inherited bold and italic.
Two interior spans can occur in either order with plain text around them.
One can set opaque RGB and regular weight while keeping face, size and
italic, and the other can turn off italic while keeping bold and color.
XLSX stores the continuation as run formatting. New notes use destination
defaults.

## Validation and filters

### Validation

Whole-number, decimal, DATE, TIME and text-length validation supports six
comparisons and inclusive `between`/`notBetween` on filled, blank, repeated
and covered cells. Plain messages, prompts, dropdowns and stop, warning and
information actions survive. Defaults allow blanks and hide prompts and
errors. Invalid saved values and caches can survive.

| Rule | Supported inputs and limits |
| --- | --- |
| Literal bounds | XML decimal spelling. DATE starts at serial 61 in 1900 or 0 in qualified 1904 comparisons. Calc can treat bare zero as an omitted interval bound. |
| Live bounds | One cell, supported name or scalar expression. DATE expressions and rolling times require the default epoch. DATE references rebase locally in either bound order. Excel can store edited January and February 1900 dates as numbers. Errors and name edits vary by editor. Multi-cell, standalone text and array bounds require loss permission. |
| Custom | Scalar `is-true-formula` accepts nonzero numbers and rejects zero and errors. Text coercion varies. Blank and blank-only rules can disable `allowBlank`. Calc can reject allowed blanks and some caller-sheet names. |

**DATE and TIME bounds**

With automatic A1 calculation, default-calendar DATE intervals with two
absolute sheet-qualified bounds preserve their blank policy through copies
and reopening if every mapped DATE interval uses fixed sheet-qualified
cells or literals.

All six 1904 DATE comparisons accept an absolute sheet-qualified cell.
Calc tracks same-sheet relative or mixed singleton bounds through sheet
edits. A mixed DATE declaration with a relative row offset sends mixed
singletons to ordinary mapping. Other explicit relative singleton 1904 `>=` bounds
require loss permission. Per-cell blank checks track copies and insertions
within 255 characters.

| 1904 DATE interval, either bound order | Blank policy |
| --- | --- |
| Two absolute sheet-qualified cells, or one and a decimal literal at least 1 | Either |
| Two decimal literals at least 1 | Deny |
| First-day fraction or signed midnight with another literal or absolute sheet-qualified cell | Either. Calc treats `+0` and `-0` as explicit midnight. |

Mixed intervals pair a fixed sheet-qualified cell and a fully relative
same-row cell. Calc A1 requires automatic calculation and a base below
row 1 and right of column A. 1904 singletons and single-column groups
accept adjacent bounds. Default-calendar single cells also accept a fixed foreign
cell with a same-row relative cell and blanks denied. The default-calendar
singleton uses ordinary mapping when the workbook also declares a DATE interval
whose live bounds need a different tracking profile. Blank-denied single-column
groups and single cells in either calendar accept farther same-row bounds with
a fixed foreign cell. With the 1904 calendar and blanks denied, a fully
relative bound can also refer to an earlier row. The workbook uses ordinary
mapping for these earlier-row bounds when another mixed DATE interval needs
different tracking. Both operators track copies, axis insertions and sheet
renames, and relative bounds follow the authored sheet. Default-calendar 0,
59, 60 and 61 stay numeric. DATE formulas use the editor calendar and error
behavior.

Singleton DATE and TIME comparisons with absolute local bounds keep the
blank flag through cross-sheet copies and reopening. In either order of
a blank-denied interval, a failing computed DATE bound such as
`DATEVALUE([.B1])` counts as zero beside a fully relative cell. Singleton
TIME comparisons and intervals accept fully relative local bounds on any
row. Intervals can pair one with a literal within native formula limits.

Multi-row TIME groups in either calendar track copies, structural edits and
renames in automatic Calc A1 with loss permission. Copied bounds keep
their sheets.

- Either blank policy accepts distinct sheet-qualified fixed bounds on other sheets.
  Single-column groups also accept bounds above or below on the authored sheet.
  `between` accepts straddling bounds. Straddling `notBetween` uses ordinary
  mapping and Calc can check a neighboring row after deletion. Same-sheet bounds above the group follow native Excel copy and edit rules. Descending, blank,
  error or deleted endpoints can change stored-value decisions.
- Blank-denied groups accept a fixed foreign cell and a fully relative same-row
  bound in either order. Translated bounds must stay outside multi-column
  recipients. Calc can differ before reopen and treats a deleted fixed bound
  as zero afterward. Excel can reject stored errors. A wide `between` can accept
  `FALSE` at zero with a preceding blank and a numeric fixed foreign bound.

**Grouped relative intervals**

Grouped TIME and default-calendar DATE intervals track row and column inserts
with automatic calculation, two fully relative bounds and the first authored
group cell as base. Same-row TIME bounds also track copies. Calc supports the
1904 DATE profiles below in A1 mode.

| Bounds relative to the group | `between` | `notBetween` |
| --- | --- | --- |
| Above-left and below-right of a multi-row group | Either blank policy | Allow. Default-calendar Calc A1 also supports denial when both bound ranges stay outside the group. |
| Above-right and below-left, outside a multi-row default-calendar Calc A1 group | Either | Either |
| Both above a multi-row group in the caller's column | Allow, or deny in default-calendar Calc A1 | Deny, or allow in default-calendar Calc A1 |
| Both below a multi-row group in the caller's column, default-calendar Calc A1 | Either | Either |
| Above and below a multi-row group in the caller's column, with disjoint group and translated bound ranges | Calc A1 DATE or TIME, either calendar and blank policy, with loss permission | Same as `between` |
| Opposite sides of a multi-column group on the base row | Allow. Calc DATE in A1 mode also permits denial. | Calc A1, either blank policy, with both translated bound ranges outside the group. TIME qualifies in either calendar. Default-calendar DATE needs multiple rows. The 1904 DATE profile also supports multi-cell groups. |
| Same row, same side of a multi-column TIME group, with disjoint group and translated bound ranges | Calc A1, either calendar and blank policy | Calc A1, either calendar and blank policy |
| Same row and side of a DATE group, with disjoint translated bound ranges | Calc A1, either calendar, blank policy and bound order, for any multi-cell group. | Same as `between` |
| Same row, opposite sides, one column across multiple rows | TIME, either blank policy | Calc A1 DATE or TIME, either calendar and blank policy |

Same-side DATE intervals require loss permission. Default-calendar and 1904
inclusion rules need translated bounds outside other bindings of the same
rule. Default-calendar Calc A1 allows either order or shared row/column
spans if both translated ranges stay outside the group. In 1904 Calc A1,
`notBetween` also accepts two same-column bounds above or below the group in
either order and with either blank policy if both ranges stay outside.
Tracked bounds treat blanks and errors as zero, reject numbers against text
and retain fractional days. Excel edits are unverified for same-side and
above/below rules. Text and stored-error decisions vary by editor.

With automatic calculation, singleton DATE and TIME rules can fix one
axis and follow the caller on the other, including cross-sheet copies.

| Comparison | Mixed-axis behavior |
| --- | --- |
| Less-than | Can fix the row. Rejects numbers against text. |
| Greater-than-or-equal | Can fix the column. Treats `#N/A` bounds as zero. |
| Both above | Either axis in default-calendar A1. Shorter guards when needed. |
| Calc greater-than, equal, not-equal | Either axis with zero relative displacement. Greater-than rejects numbers against text. Equality treats numbers as unequal to text, including formula-empty text. |

Errors count as zero within the 255-character guard limit. Other mixed
offsets use native references.

Singleton Calc TIME `between` with a fixed local axis requires the default
calendar, automatic A1 and loss permission. With blanks denied, the lower
bound uses an earlier row and a fixed column to the left. The relative
upper bound is to the left on a later row. With blanks allowed, the upper
bound uses a fixed row below and to the left. The relative lower bound is
earlier and farther left. A workbook name tracks the fixed axis, with bounds
read on the recipient sheet. Excel blank and typed decisions after edits
are unverified.

**Lists**

Literal lists keep order, duplicates, empty and formula-like text,
punctuation and Unicode in collision-free very hidden sheets. Limits are
1,048,576 items and 32,767 UTF-16 units per item.

Live lists accept one area or supported name (relative, whole-axis or
cross-sheet), with inline cells and vectors when they fit. Unqualified
areas follow the caller. Lookup uses caller coordinates on the base sheet,
defaulting to A1 on the first sheet. An explicit base must exist. Undefined
references stay unresolved. Named blanks can bypass Excel checks. Relative
sheet displacement and multi-sheet areas require loss permission.

| List source | Binding and copy behavior |
| --- | --- |
| Hidden absolute cells and vectors | Direct absolute vectors accept ODF `none` or Calc `no`. With Calc `no` and blanks denied, unshadowed workbook names can bind absolute cells or vectors, including a one-hop alias to a fixed foreign vector. |
| Typed hidden foreign row or column | Loss permission. Calc `no` with blanks allowed, a displayed Stop alert, an explicit receiving sheet and automatic calculation. A directly bound absolute foreign row or column reserves 48 entries for 2–48 authored entries, 96 for 49–96, 256 for 97–256, 1,024 for 257–1,024, or 16,384 for 1,025–16,384. Excel requires `XMATCH`. Numeric and text membership stay separate. Growth past the reserve rejects nonempty entries. A missing source permits only physically blank cells. Typed horizontal lists and vertical lists above 1,024 entries accept a formula that evaluates to empty only when the live source has a blank or an empty formula result. Larger authored columns use Excel dynamic spill references. Their typed projections resize with the source up to the worksheet row limit. |
| Hidden named foreign vectors, blanks allowed | Calc `no` with an explicit A1 base and loss permission. A direct worksheet-local name or up to 64 unshadowed workbook aliases can bind a fixed row or column on another sheet. The editable projection reserves 16,384 entries. |
| Hidden caller-row or caller-column vector | With Calc `no` and blanks denied, the caller follows an implicit local span with fixed columns or rows. Fixed-band edits and deletion follow the original sheet. If a shown rule shares a caller-row vector's original column band, both keep direct ranges with loss permission. |
| Inline `TRANSPOSE` with Calc `no` | One direct absolute vector of at least two cells. An absolute rectangle on an explicit sheet uses a lossy projection with an explicit base and blanks denied. Showing the list can change item order and captions. |
| Rectangles | With automatic calculation, `TOCOL` flattens rows into a hidden column. Numbers display in General. Direct caller-sheet copies need destination coverage. Explicit sources stay fixed, and computed lists can keep the original sheet. |
| Fixed rectangles with loss permission | Fully absolute rectangles track insertions within 256 initial cells. Direct ranges on explicit sheets, unshadowed workbook names and aliases, and worksheet-local names and one-hop aliases qualify. Identical direct sources share a projection. Copied names follow edits or rebinding. Other recognized fixed bindings warn and are omitted. |
| Workbook-named vector with fixed sheet and column | Two relative row endpoints follow the validated row on the source or another binding sheet, including copies within that sheet. Name edits and sheet renames stay live. |
| Workbook-named vector with fixed source row | Two relative column endpoints follow copies. A single-sheet workbook or one other sheet using the direct name tracks source-row edits. Receiving sheets can share across distinct rules and disjoint bases if each caller column is a range endpoint. Direct worksheet `SUM` and scalar `INDEX` stay live. Retargeting must keep relative column offsets. Other shared consumers and aliases use ordinary mapping. |

Hidden fixed Calc rectangles need a foreign A1 base. They allow 64 unshadowed workbook
aliases with Calc `no` and blanks allowed, or two in other fixed rectangle profiles.
Physical blanks qualify. Formula-empty text needs an empty source slot.

Copies keep the hidden name's scope, though Calc can drop a copied local qualifier on save.
With blanks allowed, Calc retargets up to 256 rectangle cells or 16,384 vector entries, then
rejects nonempty entries and honors the blank policy. Larger rectangular retargets
with Calc `no` and blanks denied can need reopening. Insertions can affect other projections.

Excel resizes rectangle spills to the row limit and can accept denied blanks or differ on
Booleans, zero, one and errors. Chains up to 64 aliases follow text/blank copies, axis
insertions, sheet renames and name rebinding through reopen. Worksheet-local fixed lists
follow same- and cross-sheet copies, renames and retargeting through reopen. Destination rules
stay independent.

`OFFSET` needs one dimension fixed at one. `INDEX`, `IF` and `CHOOSE` return cells, vectors
or caller-relative rectangles. Names follow rule scope. Relative inputs and `INDEX` positions
follow the validated cell. `OFFSET` anchors and one-axis `INDEX` keep ranges and aliases live.
Selector lists, inline `OFFSET` positions or sizes and projected `INDEX` positions each allow
one `LET` scope. Inline `LET` with fixed-sheet relative coordinates needs loss permission.
Out-of-grid rectangles give `#REF!`. Other out-of-grid bindings may need loss permission.

Lossy inline `FILTER` needs automatic calculation and two absolute vectors of
2–256 cells on one or two sheets. Orientation, length and starting row or column
must match. Fallbacks accept literal text, finite signed decimals and `TRUE()`
or `FALSE()`. Empty fallback text requires denied blanks and admits formula-empty
text. Zero matches without fallback, mask errors, mismatched edited lengths,
reserve overflow or growth past one extra source cell reject nonblank entries.
Named `FILTER` expressions are unsupported.

Sorting keeps a one-cell dropdown live for a direct cell or an unshadowed workbook
name for one absolute cell on an explicit sheet. Up to 64 unshadowed workbook name
aliases can lead to that fixed cell. Edits to the names keep the dropdown live while
the terminal binding stays one cell. For an alias that refers to a physically blank
cell, Calc can display zero and Excel can display an empty caption. Other sorted
lists retain authored order with a warning. Lossy conversion omits unsupported
rules with a diagnostic.
Rich messages and macros require loss permission. UTF-16 limits are 32 for titles,
255 for prompts and numeric operands, 224 for errors and 8,192 for formulas.
Adjacent bindings share rectangles, including full-grid blank rules. Missing or
duplicate IDs, invalid flags and late definitions fail.

### Filters

Representable database names become defined names. AutoFilter accepts one
row-oriented rectangle with headers per sheet. Zero-based fields combine
with AND. One field accepts two same-type comparisons or OR text selections.
Numeric and text comparisons, begins/contains/ends and negations, and
empty/nonempty tests are supported. Selections override condition attributes.
Literal wildcards are escaped.

Loss permission covers cross-column OR, excess clauses, case-sensitive text,
regex, ranking, advanced or copy filtering, deduplication, extra ranges,
headerless or column filtering, and mixed, temporal, Boolean, error or merged
domains. Unsupported predicates are omitted whole. Requested buttons can
survive. Sorting, connections and subtotals have separate diagnostics.
Supported caches are text or float/percentage/currency.

Editable criteria set `filterMode` independently of visibility. Hidden rows
outside the range and repeats spanning its boundary keep manual flags
with warnings. Collation and coercion depend on the editor. Structured
tables are outside the profile.

## Printing and views

### Print layout

Table, master and page styles inherit within their declaring part. Print areas
keep absolute unions on one sheet. Native settings cover paper, orientation,
margins, page order, first page, centering, grid, headings, end comments and
contiguous top or left titles. Margins default to zero, or 2 cm for referenced
Calc layouts without workbook defaults. Calc decimal-inch sizes include A2–A6,
ISO B4/B5, JIS B5/B6, C3–C6, C65, DL and #9–#11 envelopes. Standard sizes also
identify #9–#12 and #14.

| Layout | Support and limits |
| --- | --- |
| Breaks | Inherited/repeated `fo:break-before` and `fo:break-after`, reset by `auto`. Adjacent declarations share a full-axis break. Grid edges create no empty pages. Styles no longer change breaks. Fitting can suppress them. Excel/XSD allow 1,024 per axis, the SDK 1,022 rows and 1,023 columns. Column-flow breaks require loss permission. |
| Pagination | Integer scales 10–400%, independent fitting and one-page fitting, with first-page/fit counts through 32,767. Lossy total 2 maps to one wide by two tall for an explicit multirow column on portrait Letter without printed notes/headers/footers. Other totals use 100%. Rounded/clamped scales, side layouts, automatic master sequences, separate display/graphics policies and custom sizes require loss permission. Excel ignores custom sizes and validators disagree. |
| Headers and footers | Aligned rich multiline, first/even, blank and ordinary fallback stories. Disabled empty variants share the ordinary story when neither role needs a variant. Fixed height includes gaps and reserves margins even for blanks. Scaling adjusts reserves. Fitting fixed height requires loss permission. Excel may display lines that Calc clips. |
| Fields | Live page number/count, sheet name, file name/path and plain date/time. Calc's generated two-decimal style stays live for canonical date or nanosecond time caches. A fitting generated title without leading `+`/`-` snapshots printable ASCII, Latin-1, Extended-A/B, Latin Extended Additional letters, en/em dashes, curly double quotes and ellipses. Other titles and fixed, adjusted, unknown, formatted or explicit fields use caches. Literal/cache fallback warns. |
| Length | 255 UTF-16 units per encoded variant. Lossy truncation stops between commands and scalars. |

Calc automatic header and footer styles keep `101% 58%` superscript,
`-101% 58%` subscript and `0% 100%` baseline. Other positions, Latin fallback
for live names and dates, fractional sizes, automatic color, images, tables,
dynamic size or spacing, borders and painted backgrounds need permission.
Transparent backgrounds and image resets survive. Automatic reserve takes the
larger minimum or gap. At 100% without fitting, one ordinary line reserves its
largest font when both are zero. Edits can reflow.

Printer defaults accept empty `PrinterName` and `PrinterSetup`, enabled
`AllowPrintJobCancel` and disabled `PrinterPaperFromSetup`. Other values need permission.

### Saved views

Views keep selections, scroll, origin-relative freezes, preview, zoom and grid,
header, zero, outline and tab flags. Movable panes keep origins, active pane and
positive twips per axis. Page-break preview uses sheet zoom. Legacy pixels, mixed
freeze and split, and other preview splits use active-pane scroll with permission.
Zoom defaults to 100% or 60% in preview and clamps to 10–400% with a warning.
Fixed heights cover rows and empty ranges. Dynamic fitting and conflicting view
and print zero flags need permission.

With permission, row groups keep cells, formulas, visibility and seven outline
levels. Boundaries and collapse can differ. Column groups keep definitions and
visibility with a warning for lost controls. Hidden sheets keep cells and references.
A hidden active tab opens the next or nearest preceding visible tab. Omission opens
the first visible tab. If all tabs are hidden, the first opens with permission.

| Setting | Mapping and limits |
| --- | --- |
| Tab colors | Inherit table-style colors, including black and the older OpenOffice spelling. Conflicts keep the standard color with loss permission. |
| `ShowPageBreaks` | Independent sheet guides. Excel pagination queries can initialize them. Calc drops the hide flag on resave. View-scoped flags require loss permission. |
| `GridColor` | 24-bit RGB and `-1` resets in a 64-color palette. Visibility, cell RGB and automatic foregrounds stay independent. Other alpha colors require loss permission. |
| `VisibleAreaLeft/Top/Width/Height` | Embedded window on the first view's sheet. Twip-rounded widths and cached heights include blank repeats and hidden dimensions. RTL mirrors horizontal offsets. Missing/zero dimensions use defaults. Partial cells snap with a warning. Unknown or out-of-space geometry requires loss permission. Out-of-bounds rectangles fail. |

Configuration requires unique typed Booleans. Diagnostics identify
unmapped keys or registries.

### Workbook settings

Excel A1 string references and scalar worksheet `INDIRECT` stay active. Calc's combined
A1 mode accepts either sheet separator, though other editors can reject dots. Excel R1C1
uses explicit R1C1 arguments in scalar `INDIRECT` and generated references. Other explicit
modes need permission.

- `ScriptConfiguration` preserves workbook (`*doc*`) and sheet `CodeName` independent
  of display names. Names allow 31 UTF-16 units. Empty or unassigned values stay absent.
  Incompatible names and case-insensitive collisions warn and are omitted. Missing sheet
  bindings, duplicates and malformed scalars fail. Macro projects are unsupported.
- `LinkUpdateMode` keeps never (0), automatic (2) and application-selected (3). Prompt
  (1) uses the application setting with permission. Conversion leaves links unopened.
  Calc reports application-selected mode on import.
- Nonpositive `ImagePreferredDPI` disables resolution. Positive values need permission.
  Native save defaults disable `EmbedFonts`, `IsDocumentShared` and `EmbedOnlyUsedFonts`
  and enable the three script selectors. Opposite settings and embedded fonts need permission.
- `LoadReadonly` is independent of modify verification, protection and calculation. A
  nonzero legacy 16-bit `ModifyPasswordHash` keeps the verifier under `Unknown`. Zero
  omits it. Other forms keep the recommendation with permission. Cells stay unencrypted.

[Editor save settings](properties.md#editor-save-settings) and [package previews](properties.md#package-thumbnails).

## Properties

Optional `meta.xml` follows the shared [document-property mappings and limits](properties.md).
Core/application/custom values and saved statistics survive independently of cell values and caches.

## Limits and evidence

Unmapped drawings, charts, objects, parts and extensions require loss permission. Formula caches
and supported surrounding content survive where described. Invalid merges, encryption,
unsupported versions or scalar domains, and target bounds still fail. See
[loss handling](../README.md#loss-handling).

See the shared [failure outcomes](memory.md#streams-and-outcomes),
[working sets](memory.md#what-the-library-admits), [delivery checks](qualification.md)
and [reference evidence](conversion-baseline.md#report-separate-evidence-levels).
