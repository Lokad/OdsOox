# Spreadsheet conversion: ODS → XLSX

See the [usage example](../README.md#use-the-library) and
[stream and memory contract](memory.md) for `SpreadsheetConverter.ConvertAsync`.

## Packages and values

Input accepts ODF 1.2–1.4 in single-disk ZIP32, UTF-8 part names, stored or
deflate compression and omitted column declarations. The stored mimetype
comes first with no local extra field and a matching manifest entry. The
reader checks identities, paths, headers, manifest references and CRCs of
consumed parts. Encryption, ZIP64, DTDs and external XML entities are
unsupported. Empty script and event registries are accepted. Other registry
content is omitted with loss permission. See `tests/fixtures/SOURCE-SCHEMA.md`
in the checkout for schema and compatibility checks.

Output uses Transitional SpreadsheetML/OPC with fixed timestamps and ordering.
ZIP32 allows 65,534 parts, with sizes and offsets below the ZIP64 sentinel.
Unrepresentable or case-insensitively duplicate sheet names fail.

| Source | Mapping |
| --- | --- |
| Blanks and strings | Blanks and explicit empty strings stay distinct. Unicode uses inline strings. Leading `=` and literal OOXML escapes stay text. |
| Finite numbers and Booleans | Trimmed numeric spelling without a double round trip. Native Booleans, including false. |
| Calendar and clock values | Native numbers in the 1900 or qualified 1904 system. Fixed nonnegative durations use numeric days and elapsed formats, including over 24 hours. |
| Percentages and currencies | Original numbers, supported formats and three-letter uppercase currency codes. |
| Repeats and sparse blanks | Compact source records. Blank ranges advance coordinates without expansion. |
| Merges | Rectangles and covered-cell scalars. Overlap or missing coverage fails. |
| Hidden dimensions | Hidden rows and columns survive, including blank rows and compact column ranges. |

Limits are 1,048,576 rows, 16,384 columns and 32,767 UTF-16 units per cell or
note. Repeat arithmetic is checked before expansion. Unknown scalar types
and unmapped temporal domains fail under both policies.

ODF 1.4 error scalars and legacy Calc error caches accept `#DIV/0!`, `#NAME?`,
`#N/A`, `#NULL!`, `#NUM!`, `#REF!` and `#VALUE!`. Explicit errors use
`office:value-type="error"` and a nonempty `office:string-value`. Ordinary
strings stay text. The prose-only `office:error` attribute, unknown codes and
display-only errors fail. Unsupported captions and rich error formatting need
loss permission.

Raw paragraph tabs, CR and LF become spaces. Spaces collapse across spans
and trim at the ends. Explicit `text:s`, tabs, breaks and NBSP survive. Scalar
`office:string-value` preserves literal whitespace. Without it, loss permission
is needed to retain space-only paragraphs in multiline literals or one
trailing ASCII space in a plain single paragraph. Paragraph boundaries, hard
breaks and scalar LF enable wrapping. Conflicting no-wrap is overridden with
loss permission. Fixed row heights can clip.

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
on January 1 and calendar-formatted numbers start at serial 1. Stored numbers keep their values.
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
- Fixed-precision en-US and en-GB decimal and percentage pictures, plus en-US USD,
  keep parenthesized negatives with optional red and a matching `value()>=0` branch.
  Decimal and percentage pairs with matching locale tags and volatile sign branches can add
  an exact-zero picture with literal text and an optional fixed-precision field. A percent zero field needs
  percentage sign sections. US decimal sign sections accept a literal dollar prefix.
- Named en-US and en-GB percentages with two matching decimal places keep a literal
  positive plus, red minus and an en dash at exact zero. The en-US red-minus picture
  also accepts numeric zero. Its zero-dash picture also accepts red parentheses.
- With loss permission, named fixed-precision decimal and percentage pairs in de-DE,
  es-ES, fr-FR, it-IT and nl-NL keep red parenthesized negatives and matching nonnegative
  pictures. French ungrouped two-decimal percentages can show an en dash at exact zero
  and keep one ordinary space before `%` in both sign sections.
  Named ungrouped French two-decimal numbers can show a hyphen at exact zero.
  Excel uses its configured decimal separator.
- Named Thai kilogram pictures keep two decimals, optional grouping, red parenthesized
  negatives, and Thai digits or an en dash at exact zero, with the suffix ` กก.`.
  Grouped pictures with one required whole digit accept optional fractional digits after a
  required one. Decimal pairs can share a suffix of a space and ASCII letters with an
  optional degree sign before the letters. German two-decimal pairs also keep grouped
  ` m²` and ungrouped ` m³`.
- Qualified en-US and en-GB decimal and percentage sections keep black, blue, cyan, green,
  magenta, red, white or yellow independently of the cell font. The palette and percentage zero
  pictures require loss permission in differential formats. A fourth section accepts one text
  placeholder with literal affixes. Calc can omit affixes on formula text and typed numeric-looking
  strings where Excel applies them.
  Named ungrouped French two-decimal pictures can also use one literal prefix before the
  text placeholder with red parenthesized negatives and a hyphen at exact zero. This requires
  loss permission for decimal separators and text-prefix display.

Named currency pairs with red parenthesized negatives require the same explicit symbol
in both branches. For those en-US and en-GB pairs, matching two-decimal masks can reserve the
closing parenthesis width in the nonnegative section. Named en-GB grouped cents can use
an exact-zero en dash without a pound sign and reserve the closing parenthesis width in
both the positive and zero sections.

| Currency profile | Number pictures and sign sections |
| --- | --- |
| en-GB | Leading £ on ungrouped whole pounds or grouped and ungrouped two-decimal pounds. |
| en-CA, es-MX | Leading local dollar or peso sign on grouped and ungrouped two-decimal amounts. Named en-CA worksheet pairs also keep matching grouped or ungrouped whole dollars or cents, red parentheses, and numeric zero or a dollar sign followed by an en dash. Cent sections can reserve the closing parenthesis width in positive and exact-zero sections. |
| fr-CA | Named worksheet pairs use an ordinary space before the trailing dollar sign and red parentheses. Matching ungrouped whole dollars use numeric zero or an en dash before the dollar sign. Matching ungrouped cents use a bare en dash at exact zero and require loss permission because Excel uses its configured decimal separator. |
| en-IE | Leading € on grouped and ungrouped two-decimal amounts. |
| de-CH | Leading `CHF` and one ordinary space on two-decimal amounts. Grouped francs need loss permission for grouping separators. Named accounting pictures can show `CHF –` at exact zero and retain red parenthesized negatives. Their sign sections can group independently. Editors can use their configured separators, so these accounting pictures require loss permission. |
| de-DE, de-AT | Trailing € after one ordinary space. de-DE needs loss permission for grouped or ungrouped two-decimal euros. Named de-AT worksheet pairs keep red parentheses and numeric zero or an en dash before €. Excel and Calc can use their configured decimal and grouping separators. |
| pl-PL | Named grouped or ungrouped two-decimal zł with an ordinary space before the suffix, red parentheses and numeric zero or an en dash before zł. Needs loss permission. Excel uses its configured separators. |
| da-DK | Named grouped or ungrouped two-decimal kroner with leading `kr.`, one ordinary space, red parenthesized negatives and `kr. –` at exact zero. Requires loss permission for editor separators. |
| nb-NO | Named two-decimal kroner with leading `kr`, one ordinary space, red negatives with a leading minus and `kr –` at exact zero. Both sign sections must use the same grouping. Requires loss permission for editor separators. |
| pt-BR, sv-SE | Both require loss permission and support grouped or ungrouped two-decimal amounts. pt-BR uses leading `R$` with the same ordinary or no-break space in both branches. sv-SE uses trailing `kr` and red parentheses. Exact zero can show an en dash or use the nonnegative picture. Swedish pictures can group either sign section independently with either exact-zero choice. Editors can use their configured grouping and decimal separators. |
| es-CL | Whole pesos with an immediate `$` and red negatives that place a space and minus after the symbol. Both sections require the same grouping and explicit CLP in the same style scope. Zero uses the nonnegative picture. Grouped amounts require loss permission for editor separators. |
| id-ID | Whole rupiah with immediate `Rp` and ordinary or red parentheses for negatives. Both sections require the same grouping and explicit IDR in the same style scope. Zero uses the nonnegative picture. Grouped amounts require loss permission for editor separators. |
| tr-TR | Whole lira or two-decimal amounts with an immediate `₺` and red negatives that place a minus before the symbol. Both sections require the same precision and grouping, an explicit tr-TR currency symbol and the same style scope. Zero uses the nonnegative picture. Grouped and two-decimal amounts require loss permission for editor separators. |
| ru-RU | Whole rubles or two-decimal amounts with an ordinary space before `₽` and a leading minus on ordinary or red negatives. Both sections require the same precision and grouping, an explicit ru-RU currency symbol and the same style scope. Zero uses the nonnegative picture. Grouped and two-decimal amounts require loss permission for editor separators. |
| ms-MY | Whole ringgit or two-decimal amounts with immediate `RM` and a leading minus on ordinary or red negatives. Both sections require the same precision and grouping, an explicit ms-MY currency symbol and the same style scope. Zero uses the nonnegative picture. Grouped and two-decimal amounts require loss permission for editor separators. |
| vi-VN | Named ungrouped whole đồng, red parentheses and trailing `₫` with tight, ordinary-space or no-break-space placement. Exact zero can use the matching numeric picture or an en dash with a spaced suffix. Grouped whole amounts with one ordinary space and matching numeric zero require loss permission because editors can use their configured grouping separators. |
| ja-JP, fr-FR | Grouped or ungrouped whole yen with leading ￥ (U+FFE5) and Western digits, or ungrouped whole euros with an ordinary space before trailing €. Either can use an en dash at exact zero. Ungrouped euros with two decimal places also keep matching red negative parentheses and the ordinary space before € with loss permission because Excel uses its configured decimal separator. Differential formats need loss permission. |
| ja-JP leading minus | Whole yen with immediate ￥ (U+FFE5) and a leading minus on ordinary or red negatives. Both sections require the same grouping, explicit ja-JP currency symbols and the same style scope. Zero uses the nonnegative picture. Grouped amounts require loss permission for editor separators. |
| ko-KR | Named whole won with leading fullwidth won (U+FFE6) or narrow won (U+20A9), red parentheses and an en dash at exact zero. The sign can be tight, spaced with an ordinary space for ungrouped amounts, or spaced with a no-break space for grouped amounts. Tight ungrouped sections can show numeric zero. Excel uses its configured grouping separator. If Calc uses narrow won as the cell's currency identifier, the matching format keeps the glyph and records `KRW` in the source-value extension. Differential formats need loss permission. |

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
| zh-TW | Explicit `ROC` supports Minguo years, era names and mixed Gregorian years. Minguo year or era fields before 1912 require loss permission. Short fullwidth digits cover YYYY-MM-DD with all fields explicitly Gregorian, HH:MM:SS with optional milliseconds, and AM/PM HH:MM:SS with optional milliseconds. Padded fullwidth elapsed [HH]:MM:SS stays editable with loss permission because Excel can use Chinese numeral-unit characters in elapsed hours, such as ２十３ for ２３. Excel configured for en-US displayed Gregorian years in the tested ROC era-year picture. |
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
| ar-SA worksheets with loss permission | Named Arabic-Indic `# ??/??` pictures keep red parenthesized negatives with matching widths or one digit each for the negative numerator and denominator. Excel can show Western zero or change fraction alignment or rounding. |
| en-US, nl-NL worksheets | Cap 99 for nonnegative values and 999 for red negatives. Loss permission in differential formats. |
| Fully zero-filled numerators | Two or three digits in mixed and improper en-US, en-GB and fr-FR, or grouped en-US and en-GB. Matching ` ft` in two-digit grouped English or ungrouped mixed British and French pictures. |
| Worksheet pairs with loss permission | Red parentheses in it-IT improper `??/??` and de-DE grouped `#,##0 ??/??` capped at 99. Named en-US pairs use fixed sixteenths for nonnegative values and red thirty-seconds for negatives. Matching named en-US mixed sixteenths can require two zero-filled numerator positions. Excel can change zero padding and midpoint rounding. |
| Named grouped variable worksheet pairs with loss permission | Caps 99 and 999 with red negatives. In de-DE and fr-FR, optional or zero-filled numerators can share ` ft` or ` m`. In en-GB the shared suffix is ` m`, plus ` ft` with three zero-filled digits. In es-ES, it-IT and nl-NL, optional numerators can share ` m`. |
| Named grouped fixed worksheet pairs with loss permission | In de-DE, en-GB, es-ES, fr-FR, it-IT and nl-NL, `#,##0 ?/16`, `#,##0 ??/32` and `#,##0 ??/64` keep red negatives and optional matching ` ft` or ` m`. The same profile covers `#,##0 ?/8`, with a matching feet or metre suffix required for the British red-section profile. `#,##0 ?/4` also keeps matching sections in de-DE without a suffix and in en-GB with an optional matching ` ft` or ` m` suffix. |

Named en-GB `# ?/4` keeps red negative parentheses with loss permission. Excel can change
blank-fraction padding. Its midpoint rounding for the ungrouped picture remains open.

Named pt-BR `# ?/16` keeps matching nonnegative and red parenthesized negative pictures
with loss permission. Excel can change blank-fraction padding and midpoint rounding.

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
differently. At `±0.0625`, Excel's British grouped eighths display one eighth with
its sign and unit. Calc displays zero at that midpoint. Capped it-IT improper and de-DE or fr-FR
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

Styles resolve in their declaring part and family, in cell, parent, row, column and family-default
order. Omission continues lookup. `normal` and `none` reset properties. Cycles and missing
references fail. Flattening keeps gallery names and nondefault styled blanks. An applied nondefault
named style inheriting Western weight from another nondefault named style needs loss permission.
Its current weight survives, and ancestor edits stop propagating. An explicit Calc cell style
with a named owner takes its Western face and size from that style or the cell-family default.
It keeps its own Western weight and posture when the column default supplies bold or italic.
A cell based on the column's named style can inherit through that owner. For Calc's named
row defaults, the row supplies Western face, size, weight and posture in place of the column.
An explicit cell with a named owner takes those properties from its own style and the
cell-family default. Unstyled cells continue to follow edits to a named row owner with a
complete Western font when they use its whole native font. Partial row fonts and direct cell
font overrides retain the resolved formatting.
A Calc number in General format can follow native edits to a directly
applied named style that derives from Calc's empty named Default and directly sets Western
face, size, weight and posture. This requires the cell's whole font to match the named style,
with no competing row default or directly authored Asian or complex-script font properties.
With loss permission, the same font binding works for plain numbers carrying their style's
explicit en-US `0.00` or `#,##0.00` picture. The displayed format survives, and later edits to
the named number picture leave it unchanged.
With loss permission, General numbers can also follow Western font edits to a directly
applied named Calc style that sets face, size, weight and posture in all three script profiles.
The same binding applies to a cell style directly derived from that font-only owner with
local opaque fill, fixed centered alignment, both, or a colored thin top border whose
other edges are explicitly cleared. The local appearance stays separately editable.
Asian and complex fonts cannot remain independently editable through the named style.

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

`CONCAT` reads rows in order and accepts omissions as empty text and more than
253 arguments. Editors control coercion and text length. Generated `LET` preserves
operand order in `CONCAT`, `TEXTJOIN` and `CONCATENATE`. Conditional character
offsets, joins and reductions such as `SUM(LEN(...), LEN(...))` can share a scope.
`EXACT` returns an editable logical result.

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
| `FTEST`, `COM.MICROSOFT.F.TEST` | Two-tailed equal-variance test over independently shaped rectangles. Each sample needs ≥2 values and positive variance, or `#VALUE!`. Variance overflow gives `#NUM!`. Scaling retains subnormal variances. |
| `LEGACY.CHITEST`, `COM.MICROSOFT.CHISQ.TEST` | Right-tail test over matching actual/expected rectangles. Shape sets degrees of freedom. Skip pairs with a blank member. Text gives `#VALUE!`, zero expected gives `#DIV/0!`, and logicals count as 1/0. Scaling handles subnormal squared differences and expected literals. Finite statistics give zero on probability underflow. |
| `ZTEST`, `COM.MICROSOFT.Z.TEST` | One-sided upper tail, ≥2 numbers counting every union occurrence. Omitted population deviation uses the positive sample estimate. Empty/nonpositive supplied deviation gives `#VALUE!`. Direct and absolute named spans follow sheet insertion/removal. Excel needs three-dimensional `HSTACK`. |

T, F and Z tests skip text and blanks and count logicals as 1/0. In Z tests, scaling
protects mean and variance, direct upper-tail evaluation retains small probabilities
and exact signed accumulation keeps cancellation remainders with a small supplied
deviation. Array and formula limits can force scaled summation. Calc uses ranked
retrieval. Excel rounds subnormal worksheet values to zero.

### Calendar and duration formulas

Clock and calendar extraction and `DATE` evaluate each live scalar once with
`LET` (Excel 2021, Microsoft 365 or equivalent). Multi-cell and whole-axis operands
need loss permission. Blanks supply 0 and logicals 1/0. Empty text and errors
propagate. Editors parse text by locale.

Calendar formulas use the ODF epoch 1899-12-30 and Gregorian years 1–9999
within the limits below. Other epochs require omission. Truncation is toward
zero. `DAYS` and calendar extraction require the default null year.
`DATEDIF`, `DAYS360`, `YEARFRAC`, business-day functions, month shifts and
Calc add-ins except `EASTERSUNDAY` require it for possible text operands.
The [calendar dependency guard](#calendar-and-number-formats) covers early typed dates.

| Function | Mapping and bounds |
| --- | --- |
| `TIME(hours;minutes;seconds)` | `hours/24 + minutes/1440 + seconds/86400` without wrapping or truncating fractional, negative or multi-day inputs. |
| `HOUR(value)` | Hours 0–23 from the fractional day, including negative and multi-day serials. ISO fractional seconds stay within the hour. |
| `MINUTE`, `SECOND` | ODF nearest-second rounding with ties away from zero. Results 0–59 preserve ISO field precision and support large serials. |
| `DATE(year;month;day)` | Truncates fields and rolls months and days across years. Outside 1582-10-15–9999-12-31 gives `#VALUE!`. Years 0–99 use window 1930–2029 or an explicit positive null year through 9999. |
| `TODAY()`, `NOW()` | Live local date or date and time. |
| Calc `EASTERSUNDAY(year)` | Gregorian Easter for one year in 1583–9956. Calc applies integer coercion and the saved null-year window to 0–99. Excel returns negative results numerically. Date formatting cannot display them. |
| `DAYS(end;start)` | Subtracts fractional scalar serials. Text follows Gregorian `DATEVALUE` rules even with a numeric operand. Calc can retain text time fractions. |
| `DATEDIF(start;end;unit)` | Floors serials. Units `d`, `m`, `y`, `md`, `ym`, `yd` ignore case. Gregorian anniversaries roll excess days into the next month. Day counts accept signed 32-bit serials. Reversed dates give `#VALUE!`. |
| `DAYS360(start;end;method)` | Truncates Gregorian serials for 30-day months. Omitted or false uses directional U.S. counting with its starting February month-end rule. True uses European counting and caps both days at 30. |
| Calc `ORG.OPENOFFICE.WEEKS`, `MONTHS`, `YEARS` | Truncate scalar start, end and mode. Mode 0 gives signed elapsed whole units. Mode 1 counts Monday, month or year boundaries. Months and years use Gregorian dates. Weeks uses bounded signed 32-bit arithmetic. |
| Calc `ORG.OPENOFFICE.DAYSINMONTH`, `DAYSINYEAR`, `WEEKSINYEAR`, `ISLEAPYEAR` | Truncate one Gregorian serial. Return days in its month or year, ISO weeks in its Gregorian year or a 1/0 leap-year flag. |
| `YEARFRAC(start;end;basis)` | Positive Gregorian interval in either order. Default basis 0 uses U.S. 30/360 with February month-end rules. Bases 1–4 use actual/actual, actual/360, actual/365 and European 30/360. Calc actual/actual uses 366 within one leap year. |
| `NETWORKDAYS(start;end;holidays;workdays)` | Floors Gregorian serials, counts inclusively and negates reversed intervals. |
| `WORKDAY(start;offset;holidays;workdays)` | Truncates start, offset and holidays. Counts signed workdays from the next day. Zero keeps the start. Gregorian start and result. |
| `EDATE(start;months)`, `EOMONTH(start;months)` | Truncate both operands. `EDATE` clips the day to the destination month. `EOMONTH` returns its last day. Gregorian start and result. |
| `YEAR`, `MONTH`, `DAY` | Gregorian components of the floored serial in `DATE`'s result range. Negative serials survive without a fictitious 1900 leap day. |
| `WEEKDAY(date;type)` | Types 1–3 and 11–17. Default 1 counts Sunday as 1. Empty or invalid gives `#VALUE!`. |
| `WEEKNUM(date;mode)` | Modes 1, 2, 11–17, 21 and 150. Default or empty uses 1. Invalid gives `#VALUE!`. Conventional week 1 contains January 1 and counts can reach 54. |
| `ISOWEEKNUM(date)` | ISO weeks, as in `WEEKNUM` modes 21 and 150. |

Calc add-ins take numeric serials and unzoned ISO dates or timestamps. Other
text uses editor coercion. Date-difference modes accept logicals.

`NETWORKDAYS` and `WORKDAY` default to Saturday and Sunday weekends.
Custom weeks take seven Sunday-first numeric or logical flags in a constant
array, row or column. Holidays take a numeric scalar, constant array or explicit
range. Ranges skip blanks and text. Calc can count numeric text in ODS `WORKDAY`.

The `COM.MICROSOFT` aliases `NETWORKDAYS.INTL` and `WORKDAY.INTL` take a live
weekend code or Monday-first mask before holidays. `WORKDAY.INTL` floors start,
offset and holidays. Alias holiday arrays also take numeric text, ISO dates
and timestamps, and empty strings. Locale-dependent date text needs loss
permission.

Complete Calc `NETWORKDAYS`, `NETWORKDAYS.INTL` and `WORKDAY.INTL` use a
single-cell array for an explicit multi-cell holiday column or one fixed by an
unshadowed workbook name. Applicable bounds, offset and weekend operands must
be local cells.

Calendar extraction keeps midnight precision and whole-hour rollover for ISO dates
and date-times separated by a space or `T`. Numeric text keeps its serial. Week
functions floor serials even at out-of-range negative and large values, and
truncate modes. ISO years 0001–9999 use Gregorian rules. Importers can differ at
year ends, mode 150 and extreme serials.

Direct generated date and day-count operands share `LET` within native limits.
Larger expressions keep their scopes. A direct `IF` operand with a scalar
predicate evaluates only the selected branch. Pinned Calc can import empty text
as blank or reject nested `LET`.

### Criteria and lookup formulas

**Matching.** Text criteria and lookup keys compare whole cells case-insensitively.
Logicals become `TRUE` or `FALSE`. Number-to-text conversion and Unicode folds
such as `ß` to `ss` vary by editor.

| ODF mode | Text criteria and keys |
| --- | --- |
| Default regex | Escaped punctuation is literal. Criteria with regex operators require loss permission. Regex lookups skip blanks and need Microsoft 365 regex functions plus an authored pattern or choice of patterns. Unsupported ICU syntax and arbitrary editable regex keys require loss permission. |
| Literal | Punctuation is literal. |
| Wildcard | Editable keys support `*`, `?`, `~*`, `~?` and `~~`. Active criteria wildcards require Microsoft 365 or equivalent `REGEXTEST` support. |

**Conditional aggregates.** Explicit ranges support numeric and logical literals, numeric
comparisons, empty strings, and whole-cell text equality and inequality. Names and validation
helpers require fixed sheets and axes. Single-cell arrays distinguish numbers, text, logicals,
blanks and errors.

`SUMIF` and `AVERAGEIF` use the criteria range for omitted values. An explicit
value range projects the criteria shape from its top-left cell, clipped to the grid.
Standalone literal `COUNTIF` over a bounded direct local area returns zero for no
matches and `#REF!` after full deletion if its guard fits XLSX formula limits.

`COUNTIFS`, `SUMIFS`, `AVERAGEIFS`, `COM.MICROSOFT.MINIFS` and
`COM.MICROSOFT.MAXIFS` AND up to 127 pairs over equal-shaped ranges. Literal
conditional averages, `MINIFS` and `MAXIFS` skip blanks and text and propagate selected
errors. Literal averages share the match mask with `LET`, skip logicals (which Calc can
count) and return `#DIV/0!` without numbers. Extrema count logicals as 1/0 and return
zero without numeric or logical matches.

**Live numeric criteria.** A bare `N(cell)` matches numbers and logicals.
An ordered criterion joins `"<"`, `"<="`, `">"` or `">="` with `N(cell)`.
Blank and text thresholds become zero. Ordered comparisons follow Calc's
rendered precision, including the upper finite scientific decade, and
approximate outside exact integers below 2^53. Excel can flush subnormals to zero.

Standalone Calc `COUNTIF` with a bare threshold takes a direct multi-cell area
and skips blanks, text and range errors. The threshold and area may be on
different sheets. A threshold error precedes `#REF!` for a deleted area or
sheet. Unsupported uses keep the cache. With loss permission, `"="&N(cell)`
over a local area also matches exact numeric text using the editor's decimal
separator. That threshold must be an exact integer with magnitude below 2^53
or the binary value of a multiple of 0.01 with magnitude below 10^12.
Other thresholds return `#N/A`.

Ordered `COUNTIF` and `SUMIF` support direct columns. This `SUMIF` profile
needs a value column of equal height. The remaining live profiles below
require loss permission. A direct area stays on one sheet. Local references
are unqualified references on the formula's sheet. Aligned areas have the
same shape.

In Calc partial-cell mode, the five multiple-criteria functions accept one or two
live ordered thresholds and one physical blank or occupied criterion over bounded
direct multi-cell areas. `""` and `"="` match physically blank cells.
`"<>"`, all-star wildcard patterns, and the regular expression `(?s).*` match
occupied cells, including formulas that return empty text. In regular-expression
mode, a single-cell Calc matrix formula also accepts one ordered threshold and a
case-sensitive substring such as `(?-i:cat)` over `IF(ISTEXT(range);range;"")`.
The two range references in the projection must be identical. The projected
criteria and other input areas start aligned. The substring can contain up to
32 ASCII letters, digits, spaces, hyphens or underscores. In wildcard mode,
the same matrix profile accepts a literal body between two stars, such as
`*20-*`. Its body must contain an ASCII digit and can also contain spaces,
hyphens or underscores, up to 32 characters. Other partial-cell criteria
stay cached because they can depend on the displayed value.

| Single criterion | Supported inputs |
| --- | --- |
| Bare `SUMIF` and `AVERAGEIF` | Direct local multi-cell criteria area, threshold on any sheet, and omitted values or a direct value anchor or range for the top-left projection. |
| Ordered `SUMIF` and `AVERAGEIF` | With omitted values, one direct row or rectangle supplies both inputs. The area and threshold may be on other sheets. With explicit values, direct criteria and value references use the top-left projection. The ordered threshold can be on any sheet in the workbook. |
| Ordered `COUNTIF` | Direct row or rectangle of 2 to 1,048,576 cells. The area and threshold may be on other sheets. A threshold error precedes `#REF!` after deletion. |

| Multiple criteria | Supported inputs |
| --- | --- |
| One ordered threshold | `SUMIFS`, `AVERAGEIFS`, `MINIFS` and `MAXIFS` accept equal-height direct local columns. |
| Two ordered thresholds | All five functions accept aligned direct local multi-cell criteria and value areas. Standalone value reductions also accept such areas and thresholds on any sheet. `COUNTIFS` accepts foreign areas when at least one threshold is foreign. |
| Three ordered thresholds or one or two with a numeric literal | All five functions accept aligned direct multi-cell areas and thresholds on any workbook sheet. The literal can appear in any criterion position. |
| Ordered singletons | All five functions accept two or three ordered thresholds over local one-cell ranges with explicit identical relative endpoints. With two ordered thresholds, `COUNTIFS`, `MINIFS` and `MAXIFS` also accept those direct ranges on any sheet in the workbook. |
| Two bare thresholds or one bare and one ordered | All five standalone Calc functions accept aligned direct local multi-cell areas. Bare `N(cell)` and mixed thresholds may name direct cells on any workbook sheet. Mixed criteria work in either order with aligned direct multi-cell ranges on any workbook sheet. With two bare thresholds, `COUNTIFS` accepts foreign criteria areas, and `SUMIFS` and `AVERAGEIFS` accept a foreign value area with local criteria areas. |

With one or two ordered thresholds, a quoted integer or integer percentage of
up to 15 ASCII digits may have a sign and leading zeros. Percentages end in `%`.
These criteria compare numbers and logicals numerically and match cell text with
the original spelling. Whole-cell wildcard, regular-expression and literal modes
preserve that behavior. Decimal separators, scientific notation, and other quoted
numeric spellings stay cached. One or two ordered thresholds also accept a direct
`NUMBERVALUE` criterion with both decimal and group separators explicitly supplied
as different `.` and `,` literals. The signed decimal text can use up to 15 ASCII
digits with no grouping. This criterion matches by numeric value.
With one or two ordered thresholds and one numeric or qualified quoted literal,
individually bounded direct multi-cell ranges may start unequal. The formula stays
editable and reports a shape error until all ranges align. Excel reopened the tested wildcard cases after sheet
renames and range repairs.

Live Calc value reductions skip blanks and text and count logicals as 1/0. A separate
value area propagates the first selected error in column order even after shrinking to one row.
Sums and averages use compensated accumulation. Without selected numbers or logicals, sums
and extrema return zero and averages return `#DIV/0!`. The single-criterion
and aligned area reductions allow up to 1,048,576 positions per area.
Growth above that cap gives `#VALUE!`.

Calc sums, averages and extrema check thresholds before their missing ranges, in reverse
criteria order. A single ordered threshold error also precedes unequal ranges. With
three ordered criteria, unequal sizes in the last two ranges precede the first threshold
error. XLSX reports unequal ranges as `#VALUE!` (Calc `Err:502`) and deletion as `#REF!`
(Calc can reopen deleted ordered criteria and deleted wildcard `SUMIF` inputs as
`Err:504`). Generated formulas must fit XLSX size and nesting limits.

With loss permission, whole-cell wildcard `COUNTIF` and `SUMIF` take one
editable local criterion and bounded, matching local areas. The editor
controls matching and coercion. Deletion gives `#REF!`. Other dynamic
criteria, locale-dependent coercion, unqualified tilde escapes, ordered
text criteria and 3-D ranges also require loss permission.

**Database functions.** `DSUM`, `DCOUNT`, `DCOUNTA`, `DAVERAGE`, `DMIN`, `DMAX`,
`DPRODUCT`, `DGET`, `DVAR`, `DVARP`, `DSTDEV` and `DSTDEVP` accept editable
database and criteria rectangles in literal and wildcard modes, with fields
selected by index or header. Up to 16,384 condition cells combine with AND
within rows and OR across populated rows, including inserted rows.
Headers alone and empty conditions match all records.

Ranges accept fixed workbook and sheet-local names, aliases, database range
names and inline or named `OFFSET`, `IF` (including an `NA()` branch),
`CHOOSE` and `INDEX` expressions. `INDEX` selects same-sheet areas by scalar
position. Named `CHOOSE` and `INDEX` can read very hidden sheets.

Caller-relative positions accept `NORMDIST`, `NORMINV`, `LEGACY.NORMSDIST`,
`LEGACY.NORMSINV`, `LOGNORMDIST`, `LOGINV`, `EXPONDIST`, `WEIBULL`, `PHI`,
`GAUSS`, `ERF`, `ERFC`, `STANDARDIZE`, `MOD`, `POWER`, `^`, `SQRT`, `LN`,
`LOG10`, `LOG`, `ASIN`, `ACOS`, `EXP`, their producer aliases and supported
native scalars. Scalar `IF` supports six comparisons of results, cells or
numeric literals, plus case-sensitive cell equality and inequality.
`AND`, `OR` and `NOT` accept numeric predicates. `AND` and `OR` also accept
direct cells. `IFNA` catches `#N/A` in positions and predicates.
Positions outside the grid give reference errors.

| Functions | Sample and result rules |
| --- | --- |
| Numeric reductions | Use numbers, count logicals as 1/0 and propagate selected field errors. Without numbers or logicals, averages, variance and deviation give `#DIV/0!`, and sums, products and extrema give zero. Sample variance and deviation require two values. Excel flushes subnormal results to zero. |
| `DCOUNT`, `DCOUNTA` | Count all matches when the field is omitted, its index rounds to zero or it repeats the database rectangle, including aliases. Other multi-cell named fields give an argument error. `DCOUNTA` counts nonblank cells, including empty formula results. |
| `DGET` | Returns one matching field, including text, logicals and errors, also in defined expressions. No match or a selected physical blank gives `#VALUE!`. Multiple matches give `#NUM!` even with blank fields. |

Recalculation needs current array functions. Named complex `OFFSET` ranges
and short caller-sheet addresses can help fit XLSX formula limits.
Regex criteria require loss permission. Calc can lose literal empty text
and embedded line feeds on import, changing matches and nonblank counts.

**Lookups.** Bounded ranges accept absolute names. A sheet qualifier selects
that sheet's name, and local names shadow workbook names. Numbers and logicals
share a match class. Exact text keys accept literals, references and simple
numeric or logical strings. Casing and formatted text vary by editor and locale.

| Lookup | Operands and behavior |
| --- | --- |
| Exact `MATCH`, `VLOOKUP`, `HLOOKUP` | `0`, `FALSE()` or an empty final slot selects exact mode over bounded rectangles. After edits `MATCH` needs a row, column or cell. Literal and wildcard modes accept live scalar keys and fixed single-cell names. Text keys search entered text in nonblank cells, including numbers and errors. |
| Sorted legacy lookups | Sorted numeric ranges accept scalar numeric and logical keys, including `N(A1)` and other supported expressions. `MATCH` truncates modes toward zero and uses ascending order for `1` or omission, descending for `-1`. `VLOOKUP` and `HLOOKUP` use ascending ranges for `TRUE()`, nonzero numeric literals or omission. |
| Legacy modes and result indexes | Numeric or logical keys permit mode cells, fixed single-cell names and scalar expressions, including numeric text and Boolean spellings. `VLOOKUP` and `HLOOKUP` floor scalar result indexes, check dimensions with `LET` and use the editor's numeric-text coercion. Multi-cell indexes require loss permission. |
| `LOOKUP` | Numeric or logical scalars search the ascending first column of square or tall tables, or first row of wide tables. Omitted results use the opposite edge. An empty third argument supplies one zero. Explicit vectors can extend within the sheet. Named result vectors follow edits via volatile `OFFSET`. A direct text result gives `#VALUE!` in `SUM`. |
| `COM.MICROSOFT.XMATCH`, `COM.MICROSOFT.XLOOKUP` | Scalar keys, bounded vectors and fixed single-cell key and fallback names. Forward and reverse searches support exact, nearest, wildcard and regex modes. Sorted keys allow exact and nearest binary searches. A blank key searches empty text. An omitted `XLOOKUP` key searches blanks. For an error-valued key cell, `XLOOKUP` uses zero to choose the key error or fallback. |
| Live first or last exact lookup | Loss permission. Complete Calc `XMATCH` and `XLOOKUP` accept `IF(local cell,1,-1)` or the reverse. Key and fallback must be direct local cells. Search and return ranges must be direct local rows or columns of the same axis and length. Mode errors precede reference and key errors. XLSX gives `#REF!` for removed ranges and `#VALUE!` for invalid direction text or unequal ranges. Calc can report `Err:509` after removal and `Err:504` after reopen. |
| `XLOOKUP` array results | Authored arrays return rows or columns matching the bounded search axis. A single search cell uses the vertical axis. Multi-value results convert logicals to numbers. Numeric reduction keys may run more than once. |

For nearest `XMATCH` and `XLOOKUP`, linear search considers the key's match
class, and a later physical blank can beat the nearest value. Binary
search skips blanks and can scan the vector. Collation governs text order.
Calc 26.8 can miss keys or exceed the nearest-match bound in horizontal
binary search. Unmapped computed keys use native exact or nearest behavior.

`VLOOKUP` and `HLOOKUP` return logicals as numbers. Excel can display selected blanks as
empty text in standalone results or conditional branches. Type checks and arithmetic
can distinguish them from formula-produced empty text.

Loss permission covers Calc-locale sorted text in `LOOKUP`, `MATCH`, `VLOOKUP` and
`HLOOKUP`, whole axes, 3-D areas, named lookup definitions and unqualified literal
criteria. It also covers `LOOKUP` extensions of single-cell results or across sheet edges,
where Calc and OpenFormula disagree.

**Text positions.** `LEN`, `LEFT`, `RIGHT`, `MID`, `REPLACE`, `FIND` and `SEARCH` request
Excel Compatibility Version 2 to count supplementary characters once. Older Excel can
count them twice.

| Function | Scalar profiles and editor limits |
| --- | --- |
| `SEARCH` | Needle, subject and optional start. Literal mode escapes live wildcards. Wildcard mode uses criteria tokens. Regex mode accepts literals and whole `\Q…\E` quotations. Other regex requires loss permission. Direct-cell literal and wildcard calls check start, subject and needle in that order. Starts accept logical text. |
| Direct-cell `SEARCH` positions | Takes an explicit UTF-16 start and returns a character position, including after Calc resave. In wildcard mode an intact supplementary pair is one character and an interior start leaves one wildcard-matchable unit. Needs Microsoft 365 Excel with `LET`, `SEQUENCE`, `MAP` and `SCAN`. Supplementary wildcard matching also needs `REGEXREPLACE`, `REGEXTEST` and `REGEXEXTRACT`. Whole-cell `IFERROR(SEARCH(...), number)` and `ISNUMBER(SEARCH(...))` keep the mapping in literal and wildcard modes. The needle can be a direct cell or nonempty literal. Calc can return different positions or matches around line feeds after opening XLSX. Excel can miss multi-character case folds that Calc finds. |
| `FIND` | One-based case-sensitive literal search, applied per position in authored arrays. An empty needle gives `#VALUE!`. Logical text arguments become `1` or `0`. |
| Scalar `FIND` positions | Direct cells or literals preserve an explicit UTF-16 start and return character positions. `LET` and `SEQUENCE` preserve width-two positions after compatibility flag loss if start is omitted or a literal truncating to one. Whole-cell `IFERROR` supports `FIND` on two direct cells with an omitted or direct-cell start and a numeric literal fallback. |

Empty or BMP-only subjects, wildcard patterns above 4,679 Excel `LEN` units and formulas
exceeding generated size or nesting limits use native `SEARCH`. Case folding varies by
editor.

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

Groups with positive extents retain nesting, order, geometry and metadata under
one sheet, fixed-cell or resizing-cell anchor. Empty or collapsed groups, group
effects and independent child anchors require loss permission.

With loss permission, Calc's `drawooo:display="none"` keeps a fixed top-level
worksheet group, its direct rectangular member or a fixed ungrouped worksheet
rectangle hidden and editable. Strict conversion diagnoses this display policy.
Showing a group leaves separately hidden members hidden. Ungrouped rectangles
stay nonprinting. Calc can lose the separate print restriction after a
visibility-only edit and resave. Screen-only and
printer-only shapes require loss permission.

**Geometry and paint**

Plain and circular-corner rectangles, circles, ellipses and straight lines
keep editable center/radius or bounding-box geometry. Bounds round to EMUs,
including explicit zero sizes and negative positions. Shapes share picture
anchors and repeats. Solid or absent paints retain RGB, opacity and stroke
width. Unqualified default paint and elliptical corners need loss permission.
Excel keeps editable corner guides. Calc can render them differently.

Fixed, unlabeled Calc shapes support two editable profiles.

- Sheet-anchored diamonds and right triangles keep native contours, text areas
  and connection sites. Fixed right triangles retain horizontal and vertical
  flips. Calc can lose a vertically flipped shape if an edit moves it above or
  left of the sheet. Custom contours, adjustments, labels, attached connectors
  and mirroring on other shapes fall outside this profile. An upright isosceles
  triangle with Calc's standard centered apex keeps its editable native outline.
- Rectangles and full noncircular ellipses on left-to-right sheets keep rotation
  then translation up to 45° counterclockwise and below 45° clockwise. Other
  angles and skew need loss permission. Calc can lose rotated shapes moved above
  the sheet on XLSX resave.

With loss permission, plain fixed worksheet rectangles keep editable two-color
linear gradients with matching Calc drawing and insertion paint. Whole-percent
flat fill borders below 100% set the first stop. The independent border setting,
named palette and reusable insertion paint warn and are omitted. Unlabeled full
fixed worksheet ellipses also qualify without a flat fill border.

Fixed opaque ungrouped worksheet rectangles can keep native fill-dependent label
color with loss permission. Explicit RGB stays fixed. Calc can fix automatic
color on resave.

Open arcs, chords and sectors need both angles in degrees, grads or radians.
Missing angles require loss permission to omit the shape and label. Distinct
endpoints collapsing at 1/60000 degree and known collapsed bounds fail with
`UnsupportedInput`. Equal endpoints give zero sweep. Ellipse guides survive
unequal axis resizing.

Polygons, polylines and SVG paths keep editable contours and view-box scaling.
Paths support absolute and relative moves, lines, cubic and quadratic curves,
smooth reflection and closure. Unrepresentable precision fails. Untransformed
standalone worksheet paths with absolute anchors can join cardinal points
with one or two axis-aligned elliptical arcs of positive radii. One contour
needs a tight view box and can include lines and a final close. Open contours
need explicit no fill. Signed sweeps and following lines stay native after
moves and resizing. Calc retains tail-point and radius edits on qualified
two-arc paths.

Regular polygons and stars retain corner count, concavity and signed sharpness
on a 2^30-unit axis grid. Degenerate models require loss permission. Round,
bevel and miter joins and butt, round and square caps inherit. The miter limit
is four. Deprecated or unspecified joins and omission of zero-view-box paths
require loss permission. Native viewport dimensions reach 2,147,483,647.
Other elliptical path arcs, mixed open and closed filled paths, empty paths
and path groups are unsupported.

**Labels and text boxes**

Labels preserve styled paragraphs, supported script fonts, spaces, tabs, breaks,
alignment and insets. Text boxes share shape anchors, paint and shadows. They need
fixed dimensions or cell endpoints.

| Text setting | Editable range and limits |
| --- | --- |
| Wrapping | `fo:wrap-option` inherits and resets, including in empty shapes. Graphic and paragraph styles keep `style:punctuation-wrap`, including empty insertion. It requires loss permission in cells, notes and print stories. Calc can drop wrapping on save. |
| Flow | Horizontal LTR and RTL, Asian vertical (`tb-rl`/`tb`, `tb-lr`) and sideways. Paragraph direction controls start/end alignment. `page` follows the shape or anchor. Uniform vertical paragraphs can supply body orientation. Mixed and editing-time automatic directions require loss permission. Unsupported direction in cells, notes and print stories is diagnosed. Calc can misrender Mongolian text or drop horizontal column direction. |
| Tabs | Up to 32 left, center or right stops, with inheritance and resets. A fixed sheet-anchored box can keep a positive physical default interval from a direct Calc automatic paragraph style alongside explicit stops. Two-paragraph boxes require a direct interval on each paragraph. Character alignment, leaders and other intervals require loss permission. Editors can differ beyond explicit stops. |
| Languages | Latin, East Asian and complex-script languages inherit with span overrides. Empty insertion keeps one language. Conflicting insertion languages and languages in cells, notes and print stories require loss permission. |
| Line height and kerning | Automatic height uses font metrics. Horizontal LTR worksheet boxes keep direct fixed spacing to 0.01 pt, whole percentages and normal resets. Minimum, additive and font-independent spacing require loss permission. Excel applies explicit pair kerning and resets, which Calc can ignore on XLSX import. |
| Letter spacing | Physical spacing and `normal` resets in direct spans and plain paragraphs of dimensioned, ungrouped sheet-anchored boxes, with exclusive automatic label styles. Drawing or insertion styles, automatic inter-script spacing and other tracking require loss permission. |
| Paragraph geometry | Direct automatic paragraph styles exclusive to fixed ungrouped worksheet boxes keep physical left margins in horizontal LTR labels, independent of box insets. Positive left margins allow first-line and hanging indents that start inside the text body. Direct spacing before and after retains 0.01 pt precision. Calc uses the larger adjoining margin and can lose positive right margins or first-line indents at zero left margin on XLSX resave. Those cases require loss permission. |

Solid single or double underlines keep fixed paint and local text-color resets.
A bold single line also qualifies in these cases.

- An exclusive direct automatic span style with its own color selector in an
  ungrouped worksheet box.
- A fixed ordinary text box with matching automatic graphic and insertion styles,
  including explicit ordinary paragraph overrides.
- A named graphic style with fixed RGB or text-following paint and one automatic
  child exclusive to plain labels in fixed worksheet boxes.

A solid underline with its own color selector uses one line if a direct automatic
span or paragraph style or child graphic style omits the type. Other untyped
overrides of inherited double lines can need loss permission. Automatic text color
outside the rectangle profile above becomes fixed with a warning. Text links and
unsupported layout or paint effects require loss permission.

With loss permission, a fixed-width, ungrouped sheet-anchored box with one wrapping
LTR paragraph and no size bounds keeps automatic height. Edits can shrink it below
the saved minimum. Other growth settings retain saved size. Linked boxes, nested
lists or tables, and size constraints also need loss permission. Calc can drop box
flags and empty insertion defaults on save.

An ordinary fixed worksheet box with an exclusive automatic graphic style can keep
its native decorative flag. False retains alternative titles and descriptions.
True with alternatives requires loss permission. Marking a native shape decorative
in Excel clears its alternative metadata.

**Connectors and shadows**

Connectors retain straight lines, orthogonal routes of two to five segments
and open routes of one to four cubics fitting a DrawingML preset. Tolerances
are 0.01 mm at bends and 0.02 mm per axis at cubic control points. Attachments
use matching side midpoints on ordinary same-sheet rectangles. With loss
permission, one nonpreset open cubic remains an editable freeform without
routing or attachments. Other unsupported routes warn and are omitted.
Unresolved attachments keep the saved route with loss permission. Excel can
recompute bends. Calc can drop links or drawings on import.

Shape, picture and note shadows inherit visibility, RGB, opacity and signed
physical offsets. Visible shadows need color and both offsets. Hidden shadows
omit inactive parameters. DrawingML uses EMUs and 1/60000 degree. Resizing keeps
the physical offset. Blur is unsupported.

### Charts

Inline and manifest-declared charts can link series names and values to any worksheet.
Hidden cells plot by default unless excluded. Errors stay in cells.

Automatic worksheet-linked open-high-low-close charts need four live series and no legend.
Editable features include text or linked date categories, labels, and opaque rise, fall and
high-low paint. A volume overlay adds one left-axis column with fixed bounds on the right
linear price axis. Calc can switch to a category axis after rebinding. High-low-close, local
stock data, other overlays, automatic overlay price scales and legends need loss permission.

Manifest-declared bars, columns, automatic lines, areas, scatter, bubble, radar and clockwise
single-series pies and doughnuts accept chart-local tables with text labels, General numbers and
dotted ranges such as `local-table.A2:.A4`. Row-oriented tables put categories in the top row and
series names first in each data row. Editors choose the displayed orientation. Automatic clockwise
doughnuts without legends also accept two column-oriented rings, first series outside.

| Chart-local plot | Data and formatting limits |
| --- | --- |
| Bars and columns | Automatic horizontal, row-oriented and stacked layouts. Sparse positions need explicit gaps in column-oriented clusters and explicit zero in stacks. |
| Scatter | Automatic layout, independent unlinked axes, editable names and independent X/Y literals in rows or columns. At least one pair must be complete. Gaps, zeros and spans keep missing coordinates editable, including marker-only series. Generated headings stay implicit. Axes accept General, default or en-US fixed decimals and percentages with one required integer digit. Explicit en-US or de-DE grouping needs a fractional digit. Opaque straight and marker-only series keep native markers with loss permission. |
| Lines | Opaque strokes. Gaps, spans and zeros work in unstacked lines. Unmarked stacks need explicit zero and retain blanks and all-zero categories. Unlinked axes accept General and default, en-US or en-GB formats with one required integer digit. Unstacked axes also accept explicit en-US or de-DE grouping with a fractional digit. All-optional fractions and plain French or German percentages with a required fractional digit need loss permission for separators. Solid and qualified dashed series keep native markers with loss permission. |
| Radar | Complete categories in columns. Automatic unmarked lines and filled plots keep qualified opaque paint. Automatic lines and marker-only plots keep equal-sided square or diamond markers. Connected solid lines start with marker paint and stay separately editable. Series recoloring updates both in Calc. Excel can leave marker paint unchanged. |
| Areas | Blanks and all-zero categories plot at zero. Row-oriented stacks need `chart:treat-empty-cells="use-zero"`. |

Two connected marked radar series can keep independent or wholly blank values given a declared
value axis, explicit gaps and at least four categories. A blank breaks the line at its spoke.
Explicit zero plots the blank at zero on an automatic scale or one fixed from zero to a positive
maximum. Excel can store `#N/A` after array reassignment. Initial spoke order and editable values
survive. Calc can reverse the spokes on XLSX resave, which requires loss permission.

Local percentage stacks need nonnegative data, an automatic value range, 20% ticks and an
independent `0%` axis. Bars, columns and lines accept default or en-US pictures. Areas use the default.

`draw:stroke="none"` alone in an automatic chart-space style removes the white background's outline.
Local bars, columns and automatic unmarked lines keep solid RGB walls without outlines, including
qualified manual clustered columns. Empty style sections qualify. The workbook application property
keeps embedded chart generators. Other wall styles, floor paint, local formulas or formatting,
escape-like text, unqualified circular directions or series counts, external workbooks, replacement
images, 3-D plots and unlisted content need loss permission.

#### Plot types and series

- **Bars and columns** need categories and equally sized values. Automatic styles
  set orientation and clustered, stacked or percentage grouping. Percentage takes
  precedence and uses a percent scale. Local value axes accept 0–500% gap (default
  100%) and −100% to 100% overlap. Other spacing needs loss permission. Blanks leave
  gaps. Negative values keep series paint, light blue with black outlines by default.
  Editable rectangular category levels need one value direction and matching counts.
  Automatic worksheet-linked clustered columns with default spacing can share text or
  date categories, with one series per axis, the primary group first, overlapping
  independent scales and an implicit hidden date mirror. Captions use the worksheet
  or a fixed date picture. Layout and axis titles affect tick density. Mixed units,
  authored side-by-side separation and other dual-axis layouts need loss permission.
- **Areas** put categories at tick marks. Overlapping, stacked and percentage groups
  keep solid fill and outline. Blanks default to zero. Overlapping areas can leave gaps.
  Rotation, gaps in stacks and connecting across blanks need loss permission.
- **Lines and XY scatter** accept unequal lengths and support gaps, connections or
  zeros in unstacked plots. Lines can number categories and default to gaps. Scatter
  defaults to connections and uses numeric axes and separate X/Y ranges, optionally
  reusing the first X. Two worksheet-linked scatter series with separate value axes
  can share or independently set X ranges with one X per Y. Automatic layout uses
  a hidden X axis. Visible forward linear X allows automatic or fixed bounds and
  major spacing. Forward base-10 log X needs fixed positive bounds and automatic
  spacing. Automatic unstacked worksheet-linked lines can use two value axes and a
  shared, equally sized category range with a hidden mirror, primary group first.
  On source-linked dates, fixed major and minor units must match. Mixed units and
  independently visible category axes need loss permission. The calendar axis of a
  single-scale cubic spline survives with loss permission when bounds and minor spacing
  are automatic. Major spacing can use whole years, or whole days or months with a
  matching explicit base unit. Smoothing is approximate and Calc can clip crowded dates.
  Stacked and percentage lines require `chart:treat-empty-cells="use-zero"`. Lossy
  conversion uses zero for other stack policies and horizontal categories for rotated lines.
- **Column and line combinations** keep ranges, paint and markers for clustered or stacked
  columns followed by ordinary lines. Automatic clusters and straight lines can share an editable
  worksheet date range on one value axis, or use one primary column and one secondary line through
  a hidden category mirror. The date axis stays source-linked. Two fixed date intervals need matching
  units. Secondary lines keep independent scale, ticks, title and format. Both axes can share live
  rectangular category levels with one direction and matching counts. Lossy conversion omits
  hierarchical stacks, horizontal plots, percentage stacks and interleaving.
  Automatic clusters followed by lines also keep independently editable column-oriented local data,
  scales and formats. Solid or qualified dashed lines keep square or diamond markers with matching
  fill and an editor-supplied outline. One such point override per line keeps shape and size with
  series paint. Explicit gaps retain blank positions and entire blank lines. With loss permission,
  one rectangular dash keeps its width-relative length and spacing and loses shared preset edits.
- **Radar** requires categories and equally sized values. It keeps solid outlines,
  filled-radar paint and opacity, marker and point overrides, and independent axis
  directions. Blanks allow gaps, zero or spans. Stacks and axis titles need loss
  permission.
- **2-D bubbles** need equal X, Y and size ranges. A plotted point needs both coordinates and a
  positive size. Later series can reuse the first domains. Solid fills and outlines survive.
  Automatic column-oriented local tables can use independent ranges with at least one number each.
  Numeric blanks keep their positions. Zero and negative sizes stay editable and unplotted. Titles
  come from size columns. In a two-series local plot, one Y range can be blank when its X and sizes
  are complete and the other series plots a point. Excel keeps blank slots after reopening and can
  save `#N/A` after Y array reassignment. Local and linked series can put the title alone above or
  centered on each bubble. Point captions, other fields and positions, point paint, separate
  categories and alternate blank policies need loss permission.
- **Pies and doughnuts** use optional categories, gaps for blanks and one value
  range per pie or ring, including Calc's `chart:circle` series in `chart:ring` plots.
  Automatic holes use 10–90 whole percent. The default is one band's width rounded
  to a whole percent. Defaults below 10% need loss permission. Slices run clockwise
  and ring direction selects the outside series. Degrees, gradians and radians are
  accepted. Explicit counterclockwise direction and fractional degrees need loss
  permission. Angles round to the nearest degree, clockwise at a tie.

Area-and-line combinations use automatic layout and straight lines. Names and values stay live,
and the line remains independent of the stack.

| Data and area series | Value scales | Legend and blanks |
| --- | --- | --- |
| Worksheet text categories, one overlapping area | Shared automatic linear scale or a separate right axis for the line. Independent scales can be automatic or fixed from zero with a positive maximum and explicit major interval. | Explicit zero. Shared automatic scales support plain right or wide bottom legends. Independent axes also support painted legends at those docks. |
| Worksheet categories, two or three stacked areas and one line | Shared automatic linear scale. Editors choose ranges and tick labels. | Automatic right or explicitly wide bottom legend. The areas stack with zero for blanks. |
| Chart-local columns, one overlapping area and one line | Shared automatic scale. | Explicit zero. Area values may be complete or entirely blank. Typed numeric blanks stay editable and plot at zero, including line endpoints. At least one series needs a numeric value. |
| Chart-local columns, two or three stacked areas and one line | Shared automatic scale, or fixed nonnegative bounds with automatic or explicit major spacing. With positive floors, crossings can stay at zero or move within the value range and to interior whole-category positions. With a fixed major interval and zero crossings, loss permission keeps the initial minor spacing. Later major edits can change the ratio. | Typed blanks stay editable and plot at zero, including endpoint categories blank in every series. Entire series may be blank if the chart contains at least one number. |

In stacked combinations, right legends list areas in reverse band order, then the line.
Wide bottom legends follow series order. Worksheet-linked stacks, overlapping combinations with independent scales, and both local combinations
support these automatic docks with one explicit point size across scripts. They accept absent fill and
outline, or solid fill with an opaque solid outline. Fill may be opaque or have 1–99%
whole-percent opacity. Conflicting expansion direction needs loss permission. Replacing
Calc's data table can duplicate an overlapping plot's line as an area. Lossy conversion omits
plots with unsupported legends, axes or series annotations.

Cartesian strokes keep solid RGB, width, opacity and no stroke. Defaults use hairline
strokes and blue connecting lines. Bars and columns also keep solid fill, opacity and
no fill. Complex fills and dashes need loss permission. Local line dashes use one segment
or two groups of one or two, with whole-percentage lengths and gaps. Rectangular presets
default to flat caps. Either preset shape accepts square caps or round caps with gaps above
198% of the stroke width. Shared presets become separate strokes.

Line and scatter markers default to hidden. Plot, series and point styles select named or
automatic symbols. Points can hide or recolor them. Active markers are independent of lines,
inherit series stroke color and take 2–72 whole-point sizes. Local plots accept square,
diamond, circle, cross, plus, up-arrow and horizontal bar. Equal sides use whole points or
equivalent Calc hundredth-millimeter sizes. Square, diamond and circle overrides with inherited
paint keep index, glyph and size, including in-range repeats. Marker paint can lag a series
color edit or stay fixed. Unequal sizes, rounding, unsupported glyphs and image markers need
loss permission.

A series `chart:lines` overrides scatter plot flags and stroke visibility. Default lines and
unit-resolution splines use straight segments in local and worksheet-linked plots. With loss
permission, other plot splines use native smoothing and steps become straight. Line-plot
visibility flags and series-local interpolation also need loss permission.

Circular series and point paint keep solid RGB, opacity, absolute outline width
and explicit no fill or stroke. Points inherit unspecified series paint, including
no fill, and repeats retain indices. Automatic slices use theme colors. Offsets
allow 0–100 whole percent, including zero overrides. Larger offsets and out-of-range
styled points require loss permission. Calc renders multi-ring offsets on the outer
ring.

#### Axes and layout

- **Scales and crossings.** Cartesian axes keep direction and start, end or numeric
  crossings. Editors can clip crossings to the plotted range. Linear and base-10
  log scales accept independent finite endpoints, including fractional percentages.
  Missing endpoints stay automatic. Non-finite endpoints, nonpositive log endpoints,
  equal or inverted bounds and numeric scaling on category axes need loss permission.
- **Formats and tick labels.** Numeric axes keep local number, currency and percentage formats
  or worksheet links. The plot sets linked percentage scales. Automatic worksheet-linked clustered
  columns and unstacked straight lines without trendlines can keep source-linked Calc date axes
  with equal ranges. Calc can detach the link on XLSX save and keep formats and ranges. Qualified
  single-scale lines and clustered columns allow automatic spacing or positive whole days, months
  or years for each interval. Years keep their unit. Qualified single-scale lines and dual-scale
  columns can fix either bound to a whole date from March 1900 onward in the default calendar.
  Other fixed bounds or units, category or temporal formats, and replacing an incompatible fixed
  format with linkage need loss permission.
  Labels sit near the axis or outside either end of the perpendicular scale, including reversed
  scales. Bars and columns hide them by default. With loss permission, `near-axis-other-side`
  uses the usual side and hidden labels drop alternate positions. Hidden labels keep orientation.
  Whole turns normalize. Rotations within ±90° round to 1/60000 degree. Greater rotations use
  the default with loss permission. Stacked labels keep direction and need loss permission for
  any nonzero rotation.
- **Gridlines and ticks.** Cartesian axes retain major and minor grids with solid RGB,
  width, opacity or no stroke, and inward, outward, crossing or absent ticks. Scatter
  keeps both major grids. With loss permission, dashes become solid and detached ticks
  move to the axis. Supported fixed-major linear axes export a fixed minor interval
  computed from the Calc divisor. In XLSX, later major edits leave that minor interval
  fixed. Lossy conversion uses automatic spacing for a divisor with automatic major
  spacing or for fixed category or log intervals.
- **Layout.** Automatic layout ignores cached geometry and stays available with loss
  permission for partial or out-of-viewport rectangles. Complete manual rectangles
  inside the viewport use native layout. Inner `chart:coordinate-region` overrides outer
  `chart:plot-area`. Four legend positions and drawing anchors survive.

Styled legends dock at the bottom or right. Use opaque solid RGB fill and solid RGB
outline with absolute width from half an EMU before rounding through 22 inches. Set
absent paint to `none`.

| Data and plot | Legend paint | Layout and blanks |
| --- | --- | --- |
| Worksheet-linked unstacked line | Fill, outline or both | Automatic or qualified manual |
| Worksheet-linked clustered columns | Both | Automatic or qualified manual |
| Worksheet-linked XY scatter, bubble, unstacked, stacked or percentage-stacked areas, or horizontal clustered, stacked or percentage-stacked bars | Both | Automatic |
| Worksheet-linked stacked or percentage-stacked line | Both | Automatic with explicit zero for blanks |
| Worksheet-linked filled radar, unmarked radar lines or marker-only radar | Both | Automatic with gaps and no point overrides |
| Chart-local clustered columns, unstacked or row-oriented stacked areas, single-series clockwise pie or doughnut, or clustered columns followed by unmarked lines | Both | Automatic |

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

Excel notes keep authors, Unicode rich text, repeated attachments, box geometry,
visibility, alignment and shadows. Author names over 65,535 Unicode characters fail in
either policy. Dates, initials, ranges, lists, links and unmapped geometry or effects
require loss permission. With multiple notes on a cell, only the first survives.

- **Outlines and shadows.** Solid black outlines keep positive widths. Other solid
  colors use Excel's default with loss permission, including inherited colors.
  Stroke opacity has its own diagnostic. Disabled outlines leave visibility and
  shadows independent. VML shadows use Cartesian points. Excel rounds shadow opacity
  to a 16-bit fraction. Calc can ignore shadows.
- **Outline joins and dashes.** With loss permission, an existing note under Calc's
  named `Note` graphic style can keep an editable local round, bevel or miter join,
  or an inherited bevel or miter. Joins need an unmirrored solid black outline,
  positive local width, explicit 100% opacity, flat or implicit caps, a local
  start-marker reset, and no end marker, visible shadow or corner radius. An
  inherited 8:3 dash needs a positive-width black outline and local start-marker
  reset. Inherited joins and dashes become editable per-note settings with a loss
  diagnostic. Later named-style edits leave them unchanged. Excel saves the dash
  as `longDash`, which Calc reopens as solid.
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
- **Text layout.** Top, center and bottom vertical alignment survive. A note uses one
  horizontal alignment for all paragraphs, including justification. With loss
  permission, mixed horizontal alignments keep the first, vertical justification
  keeps the native setting, positive padding on bound notes uses default insets,
  and fixed height or automatic width keeps saved dimensions. Text edits can
  grow note height.
- **Inherited text font.** With loss permission, a Calc note can keep the named
  Note style's Western face and size above 10 pt after an explicit ASCII
  Liberation Sans 10 pt prefix in the same paragraph. A single plain continuation
  can include precomposed Latin-1 and Latin Extended-A letters. A prefix with
  explicit automatic color also lets the continuation keep an opaque RGB text
  color from that owner. Bold and italic can also survive when the prefix
  explicitly resets each inherited emphasis to regular. One interior span can
  set an opaque RGB color and regular weight while keeping the inherited face,
  size and italic. A separate interior span can turn off italic and keep the
  inherited bold and color. The two spans can occur in either order with plain
  text before, between and after them. One soft break can sit inside a plain
  inherited run. XLSX stores the continuation as run formatting. New notes use
  destination defaults.

## Validation and filters

### Validation

Whole-number, decimal, DATE, TIME and text-length rules support six comparisons,
inclusive `between` and `notBetween` on filled, blank, repeated and covered cells. Plain messages,
prompt-only rules, dropdowns and stop, warning and information actions survive. Defaults
allow blanks and hide prompts and errors. Invalid saved values and caches can survive.

| Rule | Supported inputs and limits |
| --- | --- |
| Literal bounds | Decimals keep their XML spelling. DATE bounds start at serial 61 in the 1900 epoch and serial 0 in qualified 1904 comparisons. Calc can treat bare zero as an omitted interval bound. |
| Live bounds | One cell, supported name or scalar expression. DATE expressions and rolling times need the default epoch. DATE expressions rebase local references in either bound order. Excel can store edited January and February 1900 dates as numbers. Editors differ on errors and name edits. Multi-cell, standalone text and array bounds need loss permission. |
| Custom | Scalar `is-true-formula` treats zero as false and other numbers as true. Errors reject input. Editors coerce text. Expressions handle blanks and blank-only rules with `allowBlank` off. Pinned Calc can reject allowed blanks and some caller-sheet names. |

**DATE and TIME bounds**

Default-calendar DATE intervals with two absolute sheet-qualified bounds keep
their blank policy through copy and reopen. This requires automatic A1 calculation
and fixed sheet-qualified cells or literals in every mapped DATE interval.

All six 1904 DATE comparisons accept an absolute sheet-qualified cell. Calc also
tracks explicit same-sheet relative or mixed bounds at the singleton base through
independent sheet edits. Mixed singletons use ordinary mapping if any mixed DATE
declaration has a relative row offset. Other singleton 1904 `>=` rules with
explicit relative bounds need loss permission. Per-recipient blank checks track
interval copies and insertions for single cells and groups within 255 characters.

| 1904 DATE interval bounds, either order | Blank policy |
| --- | --- |
| Two sheet-qualified absolute cells, or one and a decimal literal of at least 1 | Either |
| Two decimal literals of at least 1 | Deny |
| A first-day fraction or signed midnight with another literal or sheet-qualified absolute cell | Either. Calc treats `+0` and `-0` as explicit midnight. |

Mixed DATE intervals pair a fixed sheet-qualified cell with a fully relative
same-row bound. Calc A1 requires automatic calculation and a base below row 1
and right of column A.
1904 singletons and single-column groups accept adjacent bounds. Blank-denied
single-column groups in either calendar accept adjacent or farther bounds with
a fixed foreign cell. Both operators track copies, axis insertions and sheet
renames. Relative bounds follow edits on the authored sheet. Default-calendar
serials 0, 59, 60 and 61 stay numeric. DATE formulas use the editor's calendar.
Editors can disagree on errors.

Singleton DATE and TIME comparisons with absolute local bounds keep the native
blank flag through copies and reopening, including across sheets. A failing computed
DATE bound such as `DATEVALUE([.B1])` counts as zero when paired with a fully relative
cell in a blank-denied interval, in either order. Singleton TIME comparisons and
intervals accept fully relative local bounds on any row, and intervals can pair one
with a literal within native formula limits.

Multi-row TIME groups in either calendar track copies, structural edits and
renames in automatic Calc A1 with loss permission. Copies retain the bound sheets.

- Either blank policy accepts two distinct sheet-qualified fixed bounds on other
  sheets. Single-column groups also accept authored-sheet bounds above or below
  the recipients. `between` accepts straddling bounds. Straddling `notBetween`
  uses ordinary mapping, and Calc can check a neighboring row after deletion.
  For tested same-sheet bounds above the group, Excel copies and edits match
  the stock XLSX rules. Stored-value decisions can differ from Calc with
  descending, blank, error or deleted endpoints.
- Blank-denied groups accept a fixed foreign cell and a fully relative same-row
  bound for either operator. For multi-column groups, translated bounds must
  stay outside the recipients. Calc reads a deleted fixed bound as zero after
  reopen. Multi-column decisions can differ before reopening. Excel can reject
  stored errors. A wide `between` rule can accept `FALSE` at zero with a preceding
  physical blank and a numeric fixed foreign bound.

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

Same-side DATE intervals need loss permission. Default-calendar rules and 1904
inclusion also require translated bounds outside other bindings of the same rule.
Default-calendar Calc A1 groups accept either bound order and may share a row or
column span when both translated ranges stay outside the group. In 1904 Calc A1,
`notBetween` also accepts two same-column bounds above or below a multi-row group,
in either order and with either blank policy, when translated ranges stay outside.
Tracked bounds treat blanks and errors as zero, reject numbers against text and
keep fractional DATE days. Excel edits remain unverified for same-side rules and
rules with bounds above and below the group. Editors can differ on text and stored errors.

With automatic calculation, singleton DATE and TIME rules can fix one axis and
follow the caller on the other, including on cross-sheet copies. Less-than can fix
the row and rejects numbers against text. Greater-than-or-equal can fix the column
and treats `#N/A` bounds as zero. Both accept either fixed axis in default-calendar
A1. Calc greater-than, equal and not-equal also accept either fixed axis with zero
relative displacement. Greater-than rejects numbers against text. Equality treats
numbers as unequal to text, including formula-empty text. Error bounds count as zero
within the 255-character guard limit. Less-than and greater-than-or-equal use shorter
guards when needed. Other mixed offsets use native references.

Calc TIME `between` rules on authored singletons track one fixed local axis with
automatic calculation and the default calendar in A1 mode. When blanks are
denied, the lower bound is in a fixed column to the left on an earlier row.
The fully relative upper bound is to the left on a later row. When blanks are
allowed, the upper bound is in a fixed row below and to the left. The fully
relative lower bound is on an earlier row and farther left. A workbook name
tracks the fixed axis, and bounds are read on the recipient sheet. These
rules require loss permission. Excel's blank and typed decisions after edits
remain unverified.

**Lists**

Used literal lists retain order, duplicates, empty and formula-like text, punctuation
and Unicode in collision-free very hidden sheets. Limits are 1,048,576 items and
32,767 UTF-16 units each.

Live lists use one area or supported name, including relative, whole-axis and cross-sheet
references. Cells and vectors use inline ranges when they fit. Unqualified areas follow the
caller. Lookup uses caller coordinates on the base sheet, defaulting to A1 on the first
sheet. An explicit base must identify an existing sheet and cell. Undefined references stay
unresolved. Blank entries in named sources can bypass Excel checks. Relative sheet
displacement and multi-sheet areas need loss permission.

| List source | Binding and copy behavior |
| --- | --- |
| Hidden absolute cells and vectors | Direct absolute vectors accept ODF `none` or Calc `no`. With Calc `no` and blanks denied, unshadowed workbook names can bind absolute cells or vectors, including a one-hop alias to a fixed foreign vector. |
| Hidden named foreign vectors, blanks allowed | Calc `no` with an explicit A1 base and loss permission. A direct worksheet-local name or up to 64 unshadowed workbook aliases can bind a fixed row or column on another sheet. The editable projection reserves 16,384 entries. |
| Hidden caller-row or caller-column vector | With Calc `no` and blanks denied, the caller follows an implicit local span with fixed columns or rows. Fixed-band edits and deletion follow the original sheet. If a shown rule shares a caller-row vector's original column band, both keep direct ranges with loss permission. |
| Inline `TRANSPOSE` with Calc `no` | One direct absolute vector of at least two cells. An absolute rectangle on an explicit sheet uses a lossy projection with an explicit base and blanks denied. Showing the list can change item order and captions. |
| Rectangles | With automatic calculation, `TOCOL` flattens rows into a hidden column. Numbers display in General. Direct caller-sheet copies need destination coverage. Explicit sources stay fixed, and computed lists can keep the original sheet. |
| Fixed rectangles with loss permission | Fully absolute rectangles track insertions within 256 initial cells. Direct ranges on explicit sheets, unshadowed workbook names and aliases, and worksheet-local names and one-hop aliases qualify. Identical direct sources share a projection. Copied names follow edits or rebinding. Other recognized fixed bindings warn and are omitted. |
| Workbook-named vector with fixed sheet and column | Two relative row endpoints follow the validated row on the source or another binding sheet, including copies within that sheet. Name edits and sheet renames stay live. |
| Workbook-named vector with fixed source row | Two relative column endpoints follow copies. A single-sheet workbook or one other sheet using the direct name tracks source-row edits. Receiving sheets can share across distinct rules and disjoint bases if each caller column is a range endpoint. Direct worksheet `SUM` and scalar `INDEX` stay live. Retargeting must keep relative column offsets. Other shared consumers and aliases use ordinary mapping. |

Hidden fixed Calc rectangles need an explicit A1 base on another sheet. Unshadowed workbook
chains can reach 64 aliases with Calc `no` and blanks allowed, or two within the other fixed
rectangle profiles. True blanks qualify. Formula-empty text needs an empty source slot.

Calc copies of named hidden sources retain scope, though a save can drop a copied worksheet
qualifier. With blanks allowed, retargeting stays live up to 256 rectangle cells or 16,384 vector
entries. Above the reserve, Calc rejects nonempty entries and keeps the blank policy. With
Calc `no` and blanks denied, larger rectangular retargets may need a save and reopen.
Insertions can affect other projections.

Excel resizes rectangle spills to the worksheet row limit. It can accept denied blanks and
disagree with Calc on Booleans, zero, one and errors. Excel preserved workbook name chains
through 64 aliases after copying rules, inserting rows and columns, renaming sheets, rebinding
names, and reopening the file. Excel kept worksheet-local fixed lists tied to their source after
same-sheet and cross-sheet cell copies, sheet renames, name retargeting, and reopening. The
receiving sheet's own rule stayed independent. Those checks covered text and physical blanks.

Calc can declare names such as `RowSourceStep001` that resemble coordinates outside
the Excel grid. Worksheet formulas, aliases and validation lists can keep these names
when they resolve to a declaration. Valid cell addresses remain reserved.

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
name for one absolute cell on an explicit sheet. Other sorted lists retain authored
order with a warning. Lossy conversion omits unsupported rules with a diagnostic.
Rich messages and macros require loss permission. UTF-16 limits are 32 for titles,
255 for prompts and numeric operands, 224 for errors and 8,192 for formulas.
Adjacent bindings share rectangles, including full-grid blank rules. Missing or
duplicate IDs, invalid flags and late definitions fail.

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
retain all print cells. Page settings keep paper, orientation, margins, page order, centering,
grid, headings, end comments, first page and contiguous top and left titles. Margins default to
zero, or 2 cm for a referenced Calc layout without workbook defaults. Exact Calc decimal-inch
sizes include A2–A6, ISO B4/B5, JIS B5/B6, C3–C6, C65, DL and #9–#11 envelopes. Standard
measurements also identify #9–#12 and #14.

| Layout | Supported behavior and limits |
| --- | --- |
| Page breaks | Inherit and repeat `fo:break-before` and `fo:break-after`. `auto` resets. Adjacent declarations share a full-axis break, and grid edges create no empty page. Style edits leave breaks fixed. Fitting can suppress them. Excel and XSD allow 1,024 per axis, the SDK 1,022 rows and 1,023 columns. Column-flow breaks need loss permission. |
| Pagination | Integer scales of 10–400%, independent axis fitting and one-page fitting. First-page and fit counts reach 32,767. With loss permission, a total of two fits one wide by two tall for one explicit multirow column on portrait Letter without printed notes, headers or footers. Other totals use 100%. Rounded or clamped scales, side layouts, automatic master sequences, separate display or graphics policies and custom sizes need loss permission. Excel ignores custom sizes and validators disagree. |
| Headers and footers | Aligned rich multiline text, first/even variants, explicit blanks and ordinary fallback. Disabled empty variants share ordinary stories when neither role needs a variant. Fixed height includes the gap and reserves body margins even for enabled blanks. Scaling adjusts reserves. Fitting with fixed height needs loss permission. Excel can show lines Calc clips. |
| Fields | Live page number/count, sheet name, file name/path and plain date/time. Calc's generated two-decimal style stays live for canonical date or nanosecond time caches. A fitting generated title with no leading `+` or `-` snapshots printable ASCII, Latin-1, Extended-A/B and Latin Extended Additional letters, en/em dashes, curly double quotes and ellipses. Other titles and fixed, adjusted, unrecognized, formatted or explicitly valued fields use caches. Literal and cache fallbacks warn. |
| Length | Each encoded variant allows 255 UTF-16 units. With loss permission, truncation warns and stops between commands and Unicode scalars. |

Automatic Calc styles retain superscript (`101% 58%`), subscript (`-101% 58%`) and baseline reset
(`0% 100%`). Other positions, Latin fallback for live names and dates, fractional sizes, automatic
color, images, tables, dynamic sizing or spacing, borders and painted backgrounds need loss
permission. Transparent backgrounds and empty image resets are supported. The automatic reserve
takes the larger minimum or gap. At 100% without fitting, one ordinary line with both zero reserves
space for its largest font. Edits can reflow.

Printer defaults accept empty `PrinterName` and `PrinterSetup`, enabled `AllowPrintJobCancel` and
disabled `PrinterPaperFromSetup`. Other values need loss permission.

### Saved views

Views keep selections, scrolling, origin-relative freezes, zoom, preview and grid, header, zero,
outline and tab flags. Movable panes keep origins, active pane and positive twip positions per
axis. Page-break preview needs sheet-local zoom. Legacy pixel offsets, mixed freezes and splits,
and other preview splits use active-pane scrolling with loss permission. Zoom defaults to 100%, or
60% in preview, and warns when clamped to 10–400%. Fixed heights cover rows and empty ranges.
Dynamic fitting and conflicting view and print-zero flags need loss permission.

Grouped rows keep cells, formulas, initial visibility and up to seven outline levels with loss
permission. Boundaries and collapse controls can differ. Grouped columns keep definitions and
initial visibility, with diagnosed loss of outline controls. Hidden sheets keep cells and
references. A hidden saved tab yields to the next visible or nearest preceding tab. With no saved
tab, the first visible sheet opens. All-hidden workbooks unhide and open the first sheet with loss
permission.

| Setting | Mapping and limits |
| --- | --- |
| Tab colors | Inherit table-style colors, including explicit black and the older OpenOffice spelling. Conflicts keep the standard color with loss permission. |
| `ShowPageBreaks` | Sheet guides are independent of views, preview, breaks and scaling. Excel pagination queries can initialize them. Calc drops the hide flag on resave. View-scoped flags need loss permission. |
| `GridColor` | Supports 24-bit RGB and `-1` resets in a 64-color palette. Visibility, cell RGB and automatic foregrounds are independent. Other alpha colors need loss permission. |

Configuration needs unique typed Booleans. Diagnostics name unmapped keys or registries.
`VisibleAreaLeft/Top/Width/Height` set the embedded window on the first view's sheet. Twip-rounded widths and
cached heights include blank repeats and hidden dimensions. RTL mirrors horizontal offsets. Missing
or zero dimensions use defaults. Partial cells snap with a warning. Unknown or out-of-space
geometry needs loss permission. Out-of-bounds rectangles fail.

### Workbook settings

Explicit Excel A1 string references and scalar worksheet `INDIRECT` stay active. Other
explicit modes need loss permission. Calc retains its combined A1 and Excel R1C1
modes. Combined A1 accepts both sheet separators. Other editors can reject dots in
reference text. Excel R1C1 mode uses explicit R1C1 arguments in scalar `INDIRECT` and
generated reference formulas.

- `ScriptConfiguration` keeps workbook (`*doc*`) and sheet `CodeName` independently
  of display names. Empty or unassigned names stay absent. Identifiers allow
  31 UTF-16 units. Incompatible names and case-insensitive collisions warn and are
  omitted. Missing sheet bindings, duplicates and malformed scalars fail. Macro
  projects are unsupported.
- `LinkUpdateMode` keeps never-update (0), automatic (2) or application-selected (3).
  Forced prompt (1) falls back to the application setting with loss permission.
  Conversion leaves links unopened. Pinned Calc reports application-selected mode
  on import.
- Nonpositive `ImagePreferredDPI` disables resolution. Positive values need loss
  permission. Native save defaults disable `EmbedFonts`, `IsDocumentShared` and
  `EmbedOnlyUsedFonts` and enable all three script selectors. Opposite values and
  embedded fonts need loss permission.
- `LoadReadonly` is independent of modify verification, sheet protection and
  calculation. Nonzero legacy 16-bit `ModifyPasswordHash` retains the verifier under
  reservation name `Unknown`. Zero omits it. Other forms keep the recommendation
  with loss permission. Cells remain unencrypted.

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
