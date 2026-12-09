# Spreadsheet conversion: ODS → XLSX

Use `SpreadsheetConverter.ConvertAsync` for ODS. Permission means using `AllowLossy`.
[Usage](../README.md#use-the-library) · [Package and stream contract](memory.md#streams-and-outcomes)

[Values](#packages-and-values) · [Formats](#calendar-and-number-formats) ·
[Styles](#styles-and-geometry) · [Formulas](#formulas-and-names) · [Charts](#charts) ·
[Validation and filters](#validation-and-filters) · [Printing and views](#printing-and-views)

## Packages and values

Output is Transitional SpreadsheetML with fixed ZIP timestamps and entry order, up to 65,534
parts within ZIP32 size and offset limits. Sheet names must be representable and case-insensitively unique.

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
formatting require permission.

Raw paragraph tabs, CR and LF collapse to spaces and trim across spans.
Explicit spaces, tabs, line breaks, NBSP and scalar whitespace survive. Without
`office:string-value`, a space-only paragraph in multiline text or one trailing
ASCII space needs permission. Paragraph breaks, hard breaks and scalar LF
enable wrapping. Conflicting no-wrap needs permission. Fixed row heights can clip.

### Calendar and number formats

#### Date systems

| Epoch | Mapping and limits |
| --- | --- |
| 1900 | Jan 1 → 1, Feb 28 → 59, Mar 1 → 61. No Feb 29. Before March, Excel can show the previous weekday and Calc the previous day. Calendar-formatted numbers start Mar 1. Earlier typed dates fail with numeric/elapsed pictures, formulas or active value-validation predicates. Prompt-only controls and unused rules exempt. |
| 1904 | Native for chart-free workbooks with a Jan 1, 1904 epoch, typed dates from Jan 1 and calendar-formatted numbers from serial 1. Stored numbers unchanged. Other 1904 workbooks or epochs use 1900 with loss permission. |

Years 1900–9999, unzoned clocks and XML `24:00:00` use 100 ns resolution. Zoned or earlier dates,
rounding across days, negative durations and durations with months or years fail. Fixed duration < 2,958,466 days.

Calendar algorithms, dependent matching formulas, displayed precision, partial-cell matching
and iteration need permission. Calculation mode is covered under [saved results](#defined-names-and-saved-results).

Typed dates, times, percentages and currencies preserve ODF `office:*` type, value and unit
in `extLst/ext` (URI `urn:lokad:odsoox:source-scalar:1`) as `scalar` in
`urn:lokad:odsoox:source-data:1`, with canonical calendar or ISO-duration spelling.
Native display and calculation use floating-point precision.

#### Number pictures

The declaring part supplies inherited, common and default pictures. Typed fallbacks use ISO
dates/clocks, elapsed hours with milliseconds, and two decimals for percentages and amounts
with literal currency codes. Omitted precision uses General.

| Profile | Fields and limits |
| --- | --- |
| Native fields | Padding, grouping, optional decimals, scientific notation, quoted literals, Gregorian fields/localized names, clocks, elapsed fields, AM/PM, percentage scaling and text placeholders. One UTF-16 spacing `number:fill-character` in explicit worksheet fields. Chart, extra and General fills need permission. |
| Scaling | Powers of 1,000 through divisor exponent 128 plus decimal slots and two percentage slots. Engineering intervals 2–30 retain mantissa padding at any value. Other factors, grouped padding beyond the interval and overlength zero sections need permission. |
| Embedded text | Ungrouped decimals, `number:embedded-text` at explicit positions 1–30 from the right or before shorter numbers. One space aligns optional digits. Other active replacements need permission. Excel displays whole-value decimal points with empty replacement and only optional digits. |
| English signs and zero | Fixed-precision en-US/en-GB numbers/percentages and en-US USD allow optional red parentheses and matching `value()>=0`. Literal zero text and optional fixed-precision decimal/percent field require matching locale tags and volatile sign branches. A percent zero field needs percent sign sections. US decimal signs allow literal dollar prefixes. |
| Signed percentages | Named en-US/en-GB two-decimal pairs, positive plus, red minus and zero en dash. en-US also allows numeric zero with red minus or red parentheses with zero dash. |
| European decimal signs | Matching fixed-precision de-DE/es-ES/fr-FR/it-IT/nl-NL numbers and percentages with red parentheses need permission for Excel separators. Named ungrouped French cents allow zero hyphen. Ungrouped French two-decimal percentages allow zero en dash and one ordinary space before `%` in both signs. |
| Unit suffixes | Named Thai ` กก.`, two decimals, optional grouping, red parentheses and Thai digits or zero en dash. With grouping and one required whole digit, optional digits can follow the required fractional digit. Decimal pairs can share space and ASCII letters with optional °. German two-decimal pairs retain grouped ` m²` and ungrouped ` m³`. |
| Paint and text | Qualified en-US/en-GB numbers/percentages keep black, blue, cyan, green, magenta, red, white or yellow independent of fonts. Differential palettes and percent zero pictures need permission. Fourth section, one text placeholder with literal affixes. Calc can omit affixes on formula text and typed numeric-looking strings. Named ungrouped French cents support text prefix, red parentheses and zero hyphen with permission for separators and text display. |

##### Currency pictures

Cents use two decimals. Matching signs share precision, grouping and explicit locale symbols.
Named red parentheses require equal explicit symbols. Zero defaults to the nonnegative picture.
Grouped automatic pairs share scope and need permission for separators.

Grouped automatic pairs preserve whole amounts and cents.

| Locale | Marker and negative section | Additional separator loss |
| --- | --- | --- |
| en-CA, en-NZ, en-HK, en-JM, en-TT | Explicit tight dollar prefix, plain or red leading minus. | — |
| en-PH, en-BZ, es-HN, zh-SG | Tight `Php`, `BZ$`, `L` or `S$`, plain or red leading minus. | — |
| es-CO, es-UY, es-PY, es-GT | Tight `$`, `₲` or `Q`, plain or red parentheses. | — |
| es-PE, es-BO, es-CR, uk-UA | Plain or red negatives. `S/-`, leading minus with spaced `Bs` or `₡`, or leading minus with spaced `грн.` suffix, respectively. | — |
| en-ZA | Worksheet pictures with spaced `R` positives and tight `R-` plain or red negatives. | All |
| zh-CN | Worksheet pictures with tight ￥ (U+FFE5) and plain or red leading minus. Match explicit zh-CN symbols. Calc can substitute the column-default font on XLSX resave. | All |

These worksheet profiles preserve whole amounts and cents with grouped automatic or ungrouped named pictures.

| Locale | Sections and named variants | Additional separator loss |
| --- | --- | --- |
| fr-CA | Spaced `$` suffix, plain or red leading minus, matching symbols. Ungrouped named red parentheses allow numeric zero, a zero dash before `$` for whole amounts or a bare dash for cents. | Grouped or cent minus, or named cent dash in Excel |
| pl-PL | Spaced `zł` suffix, plain or red leading minus. Ungrouped named signs match symbols. Named cents with either grouping allow red parentheses and numeric zero or en dash before `zł`. | Grouping or cents |
| es-AR | Tight `$`, plain or red parentheses, explicit matching es-AR symbols. | Grouping or cents |

| Locale | Other currency profiles | Additional separator loss |
| --- | --- | --- |
| en-US, en-GB | Cents can reserve closing-parenthesis width in nonnegatives. Named grouped British cents also allow a bare exact-zero en dash. | — |
| en-GB, en-IE | Leading £ on ungrouped pounds or cents with either grouping. Leading € on Irish cents with either grouping. | — |
| en-AU, cs-CZ | Whole amounts and cents, plain or red leading minus. Tight `$` in en-AU and spaced `Kč` suffix in cs-CZ. Matched signs share scope. | Grouping or cents |
| ar-AE AED, ar-EG EGP, ar-MA MAD | Grouped automatic or named worksheet whole amounts and cents, matching currency selectors and precision. RTL-marked prefixes take an ordinary space. A trailing space and minus can be red. Calc XLSX resaves can alter grouping or precision. | All |
| en-CA, es-MX | Leading local dollar or peso on cents with either grouping. Named en-CA worksheet whole amounts and cents keep matched grouping, red parentheses and numeric zero or dollar plus en dash. Cents can reserve closing width in positive and exact-zero sections. | — |
| de-CH | Spaced `CHF` and cents. Named red parentheses allow independent grouping and `CHF –` at exact zero. | Grouping or named dash |
| es-ES, el-GR, fi-FI, hr-HR, sk-SK, sl-SI, et-EE, lt-LT, fr-BE, pt-PT, de-LU | Named grouped cents. Red leading minus, spaced explicit local € suffix, numeric zero or exact-zero en dash. | All |
| it-IT, lv-LV, nl-BE | Named grouped cents, spaced € prefix, matched explicit symbols and red negatives. Minus before € in it-IT and after the space in lv-LV and nl-BE. | All |
| de-DE, de-AT | € suffix after one space. Named cents match sign and currency locales, with red parentheses and numeric zero or en dash before €. | German cents and named Austrian cents |
| nl-NL | Named cents with leading € and ordinary space. Plain or red trailing minus, matched grouping and explicit nl-NL symbols. | All |
| da-DK, nb-NO | Named cents. Danish spaced `kr.` takes red parentheses, either grouping and `kr. –` at zero. Norwegian spaced `kr` takes red leading minus, matched grouping and `kr –` at zero. | All |
| pt-BR, sv-SE | Cents with either grouping and zero en dash or nonnegative picture. Brazilian `R$` takes matching ordinary or no-break space. Swedish trailing `kr` keeps red parentheses and independent grouping. | All |
| es-CL, id-ID | Whole amounts with matching grouping and explicit CLP or IDR in one scope. Tight Chilean `$` takes space and minus on red negatives. Tight Indonesian `Rp` takes plain or red parentheses. | Grouping |
| tr-TR, ru-RU, ms-MY | Whole amounts and cents, matched signs in one scope. Leading minus with tight `₺` (red only), spaced `₽` suffix or tight `RM` (plain or red). | Grouping or cents |
| vi-VN | Named ungrouped whole amounts with red parentheses and tight or spaced `₫` suffix. Ordinary or no-break space. Numeric zero or en dash with spaced suffix. Grouped whole amounts need ordinary space and matching numeric zero. | Grouping |
| fr-FR | Ungrouped whole euros allow a bare exact-zero en dash. Ungrouped cents keep matching red parentheses and spaced € suffix. Named cents with either grouping allow numeric zero or en dash with spaced suffix. Differential formats need permission. | Euro cents in Excel |
| ja-JP | Whole yen, Western digits, leading ￥ (U+FFE5), either grouping and optional zero en dash. Differential formats need permission. Matched whole-amount signs in one scope allow tight ￥ and plain or red leading minus. | Grouping for leading minus |
| he-IL | Whole amounts and cents, matched signs in one scope. U+200E before ₪, then one ordinary space before the minus in plain or red negatives. | Grouping or cents |
| ko-KR | Named whole amounts, leading fullwidth won (U+FFE6) or narrow won (U+20A9), red parentheses and zero en dash. Tight symbol, ordinary space for ungrouped amounts, NBSP for grouped amounts. Tight ungrouped pictures allow numeric zero. Excel uses configured grouping. Matching Calc narrow-won identifiers retain the glyph and record `KRW` in the source-value extension. Differential formats need permission. | — |

Other conditional/colored styles, unmapped locales, automatic ordering and implicit currency
symbols need permission. Limits are 30 digit or decimal positions, seven fractional second digits,
255 characters per code and 200 custom codes per workbook.
[Excel number formats](https://support.microsoft.com/en-us/excel/get-started/available-number-formats-in-excel).

#### Locales, calendars and numerals

`number:rfc-language-tag` overrides split two-letter language/country codes and supports
four-letter scripts. Lone `en` or `US` selects en-US. Fixed IDs include numeric regions such as en-029. Unscripted
Azerbaijani uses Latin. Explicit chart tags require fixed IDs.

Worksheet fallbacks are fr-DZ → fr-FR, sw-TZ → sw-KE, gsw-CH → de-CH, en-KE → en-GB
and ca-AD → ca-ES. Ungrouped pt-AO two-decimal numbers and percentages use pt-PT. Grouping and localized date names need permission.
[Microsoft locale IDs](https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-lcid/a9eac961-e77d-41a6-90a5-ce1a8b0cdb9c).

| Profile | Supported pictures and editor limits |
| --- | --- |
| ja-JP | Explicit `gengou`, short/long eras, padded era years, mixed Gregorian years. Short fullwidth digits for HH:MM:SS with optional milliseconds and Gregorian YYYY-MM-DD, YYYY年MM月DD日, YYYY年M月D日. Long eras with year/MM/DD or year年MM月DD日 need all fields in `gengou`. Gregorian weekday variants are unpadded dates with short weekdays or padded dates with long weekdays in fullwidth parentheses, and YYYY-MM-DD plus space and short weekday. Padded all-`gengou` dates allow either weekday width in fullwidth parentheses. |
| zh-TW | Explicit `ROC`, Minguo years, era names and mixed Gregorian years. Pre-1912 Minguo year or era fields need permission. en-US Excel can show Gregorian years in ROC era-year pictures. Short fullwidth digits for explicit Gregorian YYYY-MM-DD, worksheet YYYY年M月D日 with independent month/day padding, and HH:MM:SS with optional milliseconds and leading AM/PM. Padded fullwidth [HH]:MM:SS needs permission for Excel’s Chinese numeral units, such as ２十３ for ２３. |
| Thai | Gregorian or Buddhist fields with Western or Thai digits. Mixed years need diagnosed Gregorian fallback. Qualified leading eras use literal captions with editable dates and clocks. Short Thai digits for worksheet HH:MM:SS with optional milliseconds and either AM/PM position, elapsed [HH]:MM:SS and [MM]:SS with optional milliseconds, [SS].000, whole numbers with optional standard grouping, decimals, percentages, mixed `# ??/??` and explicit baht prefixes. Split script integer fonts use the Western face with a diagnostic. Calc can drop a separate Thai tag when baht pictures switch to Western digits. |
| fa-IR | Persian dates need `persian` on every field, with permission for mixed calendars. Short Persian digits for dates/numbers. Calc displays Gregorian dates and Western digits in scientific notation. |
| Arabic and Hebrew | Gregorian dates. Saudi Arabic Hijri weekdays with Western digits keep their names alone or beside Gregorian dates. Short Arabic-Indic digits for Arabic Gregorian dates/numbers. |
| my-MM | Short Burmese digits for dates, currency, numbers, padded worksheet HH:MM and elapsed [HH]:MM with optional seconds/milliseconds. Wrapped padded clocks allow trailing Burmese AM/PM. Worksheet percents `0%`, `0.0%`, `0.00%`, `#,##0.00%`. Omitted transliteration uses Western digits. Calc may substitute its default percent picture on ODS import or change currency/fraction display. |

Short native digits in South Asian locales follow these profiles.

| Field | Locales and exact pictures |
| --- | --- |
| Devanagari or Bengali | hi-IN, mr-IN, ne-NP, bn-IN and bn-BD allow two-decimal numbers and percentages, HH:MM:SS with optional milliseconds and YYYY-MM-DD with explicit Gregorian fields. |
| Gujarati | gu-IN allows ungrouped two-decimal numbers and percentages, HH:MM:SS.000 and fully Gregorian YYYY-MM-DD. Lakh/crore grouping needs diagnosed fallback. |
| 12-hour clocks | Padded HH:MM in hi-IN with either AM/PM position or bn-BD with trailing AM/PM. Different captions in Calc and Excel need permission. |
| Worksheet elapsed | [HH]:MM:SS in hi-IN, bn-BD and gu-IN. [HH]:MM:SS.000 in hi-IN and bn-IN. [MM]:SS.000 in bn-BD. |
| Gregorian dates | DD/MM/YYYY in hi-IN and bn-IN. D/M/YYYY in gu-IN and bn-BD. Hindi and Gujarati worksheet D MMMM YYYY and named Gujarati D MMM YYYY require explicit Gregorian fields and permission for month captions. |
| Ungrouped cents | hi-IN, mr-IN and bn-IN use ₹, bn-BD uses ৳. Tight or one-space prefix, or one-space suffix. |
| Matched ungrouped rupee signs | hi-IN and bn-IN allow whole rupees or cents with red parentheses and a zero en dash. Tight ₹ or one-space suffix. Prefix also allows numeric zero. |
| Bengali grouping and signs | bn-BD allows three-digit grouping for two-decimal numbers and percentages. Matching grouped two- and three-decimal signs allow red parentheses and a zero en dash or localized digits. Grouped taka cents use tight ৳ or one-space suffix. Matched cent signs with grouped prefix, grouped suffix or ungrouped prefix keep red parentheses and a zero en dash. Grouped prefix also allows numeric zero. |

Short Thai and Burmese digits keep padded, wrapping `HH:MM:SS.00 AM/PM` with permission
for differences in hundredth-second rounding. Other calendars and numeral systems need
diagnosed fallback. Excel uses configured separators and can save fallback locale placeholders.
Calc can drop named tags on save or use its profile locale on import for sw-KE, az-Cyrl-AZ,
bs-Cyrl-BA, es-419, es-CU, es-US, fr-029, fr-CD, fr-CM,
fr-HT, fr-MA, fr-RE, hr-BA, ru-MD and both Serbian scripts in BA. Localized names and AM/PM
vary by editor and region.

#### Fractions

Fixed denominators 1–32,768. Variable maxima 1–30 explicit nines. Alignment, whole-part padding
and grouping vary independently. Omitted `min-integer-digits` selects improper fractions.
Zero keeps an optional whole part. Sign pairs share picture and locale unless specified.

| Profile | Editable pictures and limits |
| --- | --- |
| en-US, en-GB, fr-FR | `# ??/??`, `??/??`, `# ???/???`, `???/???`, `# ?/8`, `# ?/16`, `# ??/32`. British and French `# ??/??` pairs can share ` ft`. |
| de-DE, es-ES, it-IT, nl-NL | Ungrouped `# ??/??` and `# ?/16`. es-ES also allows `# ???/???`. |
| Grouped en-US, en-GB | `#,##0 ??/??` and `#,##0 ???/???` with optional matching ` ft`, plus `#,##0 ?/8` and `#,##0 ???/100`. |
| en-US worksheet | `# ??/??`, cap 99, blue negative parentheses. Matched named `value()>=1` with red parentheses below 1 needs permission in differential formats. |
| ar-SA worksheets, lossy | Named Arabic-Indic `# ??/??`, red parentheses, equal widths or one digit each in the negative numerator and denominator. Excel can show Western zero or change alignment/rounding. |
| en-US, nl-NL worksheets | Cap 99 for nonnegative values and 999 for red negatives. Differential formats need loss permission. |
| Fully zero-filled numerators | Two or three digits in mixed/improper en-US/en-GB/fr-FR or grouped en-US/en-GB. Matched ` ft` in two-digit grouped English or ungrouped mixed British/French. |
| Worksheet pairs, lossy | Red parentheses in it-IT improper `??/??` and de-DE grouped `#,##0 ??/??` capped at 99. Named en-US pairs keep nonnegative sixteenths and red negative thirty-seconds. Matched named en-US mixed sixteenths allow two zero-filled numerator positions. Excel can change zero padding and midpoint rounding. |
| Named grouped variable pairs, lossy | Worksheet caps 99 and 999, red negatives. Optional or zero-filled numerators take ` ft`/` m` in de-DE/fr-FR, ` m` in en-GB or ` ft` with three zero-filled digits. es-ES/it-IT/nl-NL take ` m` with optional numerators. |
| Named grouped fixed pairs, lossy | In de-DE, en-GB, es-ES, fr-FR, it-IT and nl-NL, `#,##0 ?/16`, `#,##0 ??/32`, `#,##0 ??/64` and `#,##0 ?/8` keep red negatives and optional matching ` ft` or ` m`. British red eighths need a suffix. `#,##0 ?/4` keeps matched signs in de-DE without a suffix and in en-GB with optional matching ` ft` or ` m`. |

Named en-GB `# ?/4` and pt-BR `# ?/16` keep matched red parentheses with permission for
Excel blank padding and Brazilian midpoint rounding. Excel midpoint rounding for ungrouped
British quarters is unverified.

Ungrouped en-US worksheet pictures allow two blank whole slots, alone or with matched signs.
Fixed sixteenths allow two optional numerator slots. Red negatives in `?? ??/??` and `?? ???/???`
and blank-whole differential pairs need permission for near-zero rounding. In Calc fixed fractions,
a maximum numerator width equal to its explicit minimum is redundant.

Extended zero-filled numerators need explicit minima and worksheet caps 99 or 999, with
optional leading slots for maxima up to 30. Other zero-filled denominators, grouped signs and
suffixes need permission, including en-US `# ??/00` capped at 99.

| Lossy fallback | Result |
| --- | --- |
| Explicit maximum through eight digits | Widen to same-width all-nine if needed. One warning covers widening, excess denominator clipping or both. |
| Omitted maximum with explicit numerator minimum 0–30 and denominator minimum 0–8 | Report a finite maximum from 9 to 99,999,999. A zero denominator minimum keeps one optional slot. |
| Other unsupported maxima or padding | General or, for fixed denominators, omit excess padding. |

Excel and Calc can differ on grouped fixed pictures, midpoint ties, near-zero fractions,
negative zero and large improper numerators. Rounding and padding change display independently
of values, caches and units. Calc uses General at 9–18 digits and 19–30 in XLSX, and one-digit
fractions at 19–30 in ODS. Editors can ignore style scope.

## Styles and geometry

Styles resolve within their declaring part and family in cell, parent, row, column and
family-default order. Omission continues lookup. `normal` and `none` reset properties.
Cycles and missing references fail. Flattening keeps gallery names and nondefault styled
blanks. With loss permission, a nondefault named style keeps inherited Western weight from
another nondefault named style as a fixed value.

Named Calc row defaults supply Western face, size, weight and posture before column defaults.
Cells with an explicit named owner use their own style or the cell-family default, keeping their
weight and posture even if the column supplies bold or italic. Cells based on the column's named
style can inherit from it. Unstyled cells using the whole native font of a complete named row
style follow its edits. An unstyled cell can also follow a complete Western-only named font
from its Calc column default. The column and its blank cells retain the same owner.
Partial row fonts and direct cell font overrides retain resolved formatting.

A directly applied named Calc style based on empty Default can keep Western face, size, weight
and posture live on General numbers when the whole cell font matches, without a competing row
default or direct Asian or complex-script properties. Its en-US `0.00` and `#,##0.00` pictures
retain current display and live Western font with loss permission.

- **Local appearance.** Direct automatic children of a complete Western-only owner can
  keep the font live beside local opaque fill, fixed centered alignment and a colored thin
  top border, alone or combined. A font-only owner also allows either local two-decimal
  picture with that optional appearance. Thin top borders require cleared side and bottom
  edges. For literal General or supported fixed-decimal numbers, a complete four-sided thin
  box can accompany local opaque fill and fixed centering under a Western-only font owner.
  The local box can explicitly clear the top edge when the owner has no border.
  Local properties stay independently editable. A literal percentage can also keep
  its local en-US `0.00%` picture while following a complete Western-only owner. A literal USD
  amount can keep the grouped en-US dollar-and-cents picture when it is the only local style change.
- **Named fill or border.** With loss permission, literal numbers can follow a complete
  Western-only owner that sets a supported two-decimal picture and either opaque fill, a
  colored thin top or bottom border, or colored thin top and bottom borders. Other edges
  must be cleared. A direct automatic child can hold a different supported picture, a distinct
  opaque fill or a whole border with the same active edges. At least one active edge color
  must differ from the owner. A child can add a colored thin bottom edge with a distinct
  thin top when the owner has only a thin top. When the owner sets top and bottom borders, a
  complete local pair can add a colored thin right edge or both thin side edges.
  A local opaque fill keeps the named Western font and a thin top, bottom or horizontal
  pair editable. A bottom-only owner also allows a different local thin bottom border
  when the other edges are explicitly clear. A named opaque fill can coexist with a
  complete local thin box.
  Both profiles can keep a distinct local two-decimal picture. Calc follows the named
  fill when it first opens the XLSX and can fix it as direct paint when it resaves.
  A distinct horizontal pair can also add only a thin left edge. The XLSX keeps the
  right edge clear. Calc can display a subsequently added named right edge after it
  saves and reopens the edited ODS.
  The child can combine the local picture with either appearance. At least one such
  child is required. Partial or clear local borders, identical whole borders, equal or
  clear local fills, equal pictures
  and named descendants stay outside the scope, as do later edits that make the whole
  owner and local values match.
  Excel can merge a wholly equal direct border into its named owner. Excel follows later
  named picture and fill edits after reopening. Calc
  materializes them on XLSX resave. Thin border color edits stay live after resaving.
  Changes to the line class, width or other edges are outside the border scope.
- **Other font owners.** With loss permission, General numbers can follow the Western font
  of an owner defining face, size, weight and posture in all three scripts. XLSX freezes the
  Asian and complex-script fonts. A direct automatic child of such a font-only owner can hold
  opaque fill and fixed centered alignment
  separately or together, or a colored thin top border with other edges cleared. With either
  local two-decimal picture, the child can combine those properties as for a Western-only owner.
  An owner declaring only Western face and weight stays editable on directly styled General numbers
  with loss permission. Size and posture remain at the values inherited from empty Default.
- **Literal civil dates and cached arithmetic.** A typed civil date can keep a local en-US
  `yyyy-mm-dd` picture and the optional fill, alignment and top border while following a
  complete Western-only owner. Date-time values, formula results and dates with inherited
  pictures keep resolved date formatting. A formula with a saved numeric result can follow the
  same owner with General or either local en-US two-decimal picture and independent appearance.
  It must add, subtract, multiply or divide two local cell references, or one local reference
  and a numeric literal. Other formula shapes, direct font overrides and cells with row styles
  keep resolved formatting.

Roman, swiss, modern, script and decorative hints share matching scoped faces. Direct hints need
a face on the same element, and face changes clear the classification. Loss permission covers
conflicting hints (alias wins), system-family selection, active pitch, unbound faces, secondary
names, quoted internal commas, conditional family changes and header/footer hints. Explicit and
inherited names survive. Named Calc resets can use the workbook default. Unused faces may omit a
family. Known drawing scope and unused aliases can suppress the pitch warning for an empty
content-local declaration.

An empty named Calc `Default` can use XLSX's `Normal` font while keeping local overrides and
the separate East Asian face. A Normal edit can update Western runs in mixed-script cells in Excel.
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
and all other fixed scalars, including Booleans and errors, right. The selector and paragraph
alignment inherit separately. Omission uses paragraph or General alignment. Type-dependent
formulas use General with loss permission. Conditional selectors and rich numeric or Boolean
displays also require permission. Typed caches survive, and edits can lose dormant alignment.

Nested spans inherit and reset against the cell font. Underline type and style inherit separately.
Width `auto` and color `font-color` use native size and text color. Separate cell underline paint
and thickness need loss permission.

Script profiles inherit separately and default to Latin. Literal cells, notes and print text use
ODF script classes and scoped aliases. Weak characters use the preceding script. Tabs, breaks and
unknown recalculated types or values use Latin. Current run fonts survive, but edits can lose
dormant choices. With loss permission, names survive and font sources and embedded fonts stay
unopened and omitted. Fixed literal pictures may use one font. Multiscript fonts, relative sizes
or script overrides on formula results or pictures require loss permission.

`style:use-window-font-color` selects automatic color independently of inherited RGB. Full
opacity and Calc's zero marker with explicit automatic color produce opaque text. Other opacities
require loss permission. Explicit false restores inherited RGB or black. Flattened cell, run, note
and conditional styles lose dormant RGB on edits. Automatic color follows system settings.
Dark-background printing remains unqualified.

Rows keep saved heights, including optimal heights, or 15 pt for uncached explicit defaults.
Fixed repeats stay separate. Explicitly styled blanks keep their style through row and column edits.

Fixed columns use 1/256-character units and 96-DPI maximum digit widths for regular Arial 10/12,
Aptos 11, Calibri 11, Times New Roman 11 and Verdana 10. Other fonts use Arial 10 metrics with a
warning. Visible styled columns with implicit widths use the 96-DPI native estimate. Named styles
keep declared widths. Excel applies the sheet default to inherited columns even after unhiding.
Calc can use its application default. DPI and font substitution affect display. Automatic and
relative sizing use Arial 10, General, with loss permission.

Table `style:writing-mode` resolves horizontal layout across defaults, parents and resets.
`lr-tb`/`lr` and `rl-tb`/`rl` set direction and `page` follows the page direction. Omission
keeps the table default. Saved views use the resolved direction. Addresses, formulas, values,
merges and text reading order stay independent. Vertical and sideways modes require loss permission.

### Protection

Unencrypted XLSX keeps edit locks and formula visibility across inheritance, resets, row and
column defaults, blanks and qualified conditional styles. Unmatched cells use the fixed style.
Results stay visible.

`loext:table-protection` preserves locked and unlocked selection and permissions for row and
column insertion or deletion, filters and pivots. It accepts XML whitespace around `true` and
`false`, historical `table` and `officeooo` names and selection aliases. Omitted options deny.
Without the element, protected sheets allow selection. Options are dormant when unprotected.
Pivot permissions are independent of pivot support.

Two-byte base64 keys with `table:protection-key-digest-algorithm` set to
`http://docs.oasis-open.org/office/ns/table/legacy-hash-excel` copy to the XLSX verifier without
password recovery, including zero and unprotected sheets. Dropping default SHA-1, second digests
and other incompatible keys requires loss permission.

`table:protected="false"` keeps style protection. True drops the independent lock with loss
permission. Malformed flags fail. Whole-cell hiding needs loss permission. The lock and formula
hiding survive, and content stays visible. A hidden number format would also hide content after
unprotection.

### Conditional styles

Ordered table-cell maps retain the six numeric comparisons and between/not-between with literal
XML decimals in their original spelling and order. Targets use common named cell styles with
inherited properties and declaring-part pictures. Differential formats keep font resets, RGB or
automatic text color, RGB fill, compatible borders, non-temporal pictures and protection.
Omitted values use the combined cell, row and column base.

Incompatible script effects fall back to Latin with loss permission. Face and size, alignment,
thick or double outer borders and temporal pictures also require permission. Supported effects
and the full predicate survive. Cell maps mask row and then column maps even without a match.
Sparse and blank bindings stay compact and valueless. Conditional diagonals use the saved base
for paint and direction and stay fixed after base edits. Calc renders qualified rules, and Excel
PDF export can differ from `DisplayFormat`.

Unsupported predicates omit the ordered map with warnings. Fixed style and data survive.
Examples include string or formula predicates, nested targets, other families, data bars, color
scales and icon sets. Editor style assignment leaves ODF map bindings fixed.

## Formulas and names

Formula prefixes resolve by namespace. Translation preserves grouping, strings, unions,
intersections and relative, absolute, qualified or whole-axis references. Repeated cells
retain authored addresses. Literals preserve exact binary64 values where Excel would
change them. Excel can flush subnormals on recalculation.
[Excel floating-point limits](https://learn.microsoft.com/en-us/troubleshoot/microsoft-365-apps/excel/floating-point-arithmetic-inaccurate-result).

With generated syntax, formulas allow 8,192 characters, 64 nested functions and 255
arguments per function. Invalid grammar or bounds fail in either policy. Dynamic spills
and label references require loss permission. Fixed arrays retain their rectangle,
element types and caches, including single-cell arrays. Results can crop, repeat a
singleton axis or fill with `#N/A`. Overlapping repeated anchors, formulas or merges fail.
Calc can display logical array elements as numbers and report a numeric `TYPE`.

Profiles include [finance](#finance), [text conversion](#text-conversion),
[numerals and radices](#numerals-and-radices), [type and reference tests](#type-and-reference-tests),
[arithmetic and arrays](#arithmetic-and-rounding), [aggregates](#product-sums-and-subtotals),
[statistics](#statistical-formulas), [dates and durations](#calendar-and-duration-formulas),
[criteria and lookups](#criteria-and-lookup-formulas), and [names and caches](#defined-names-and-saved-results).

Basic functions include `SUM`, `AVERAGE`, `MIN`, `MAX`, `COUNT`, `COUNTA`,
`COUNTBLANK`, `PRODUCT`, `SUMSQ`, `ABS`, `INT`, `TRUNC`, `ROUND`, `ROUNDUP`,
`ROUNDDOWN`, `SIGN`, `PI`, `SIN`, `COS`, `TAN`, `ASIN`, `ACOS`, `ATAN`,
`ATAN2`, `SINH`, `COSH`, `TANH`, `ASINH`, `ACOSH`, `ATANH` and `ACOTH`.
Logic and type functions include `AND`, `OR`, `XOR`, `NOT`, `TRUE`, `FALSE`,
`ISERROR`, `ISERR`, `ISNA`, `ISNUMBER`, `ISTEXT`, `ISLOGICAL`, `ISBLANK`,
`ISNONTEXT` and `NA`. Text and reference functions include `LEN`, `LEFT`, `RIGHT`,
`MID`, `LOWER`, `UPPER`, `TRIM`, `EXACT`, `REPLACE`, `REPT`, `SUBSTITUTE`,
`ROW`, `COLUMN`, `ROWS` and `COLUMNS`.

Default-calendar comparisons and scalar conditionals accept cells, literals, arithmetic,
concatenation and single-sheet `INDEX`. Logicals compare as 0/1 and Calc near-equality
distinguishes representable integers. Text equality defaults to case-sensitive and order
follows locale. Explicit true flags in ordered text or other equality profiles require
loss permission. The right-hand error wins when both cells have errors. Qualified
single-cell arrays can share comparisons or positions across branches. `AND` and
`OR` retain eager errors.

| Branch | Qualified behavior |
| --- | --- |
| `IF` | Lone condition returns a logical, omitted third returns `FALSE` and an explicit empty arm gives zero. Calc retains mixed types for cell comparisons with a numeric literal of magnitude ≥`1E-280` and one generated scope. |
| `CHOOSE`, `IFERROR`, `IFNA` | Scalar selection can preserve text, logicals and blanks. `IFNA` uses its fallback on `#N/A`. |
| `COM.MICROSOFT.IFS` | Up to 127 scalar pairs, with false for omitted conditions. One direct-cell condition or up to two plus `TRUE()` supports text coercion with literal or supported error results. Empty or unknown text gives `#VALUE!`. Two cell/number equalities followed by `TRUE()` share bindings with scalar literal or qualified error results. The second comparison runs only if the first is false. |
| `COM.MICROSOFT.SWITCH` | Up to 126 scalar pairs and a default. Direct-cell selectors and numeric literal keys can use locale-dependent spelling at one site, preferring a whole-cell call, unchanged three-argument scalar `IF` result arms, then complete scalar `POWER` operands. Blanks fall through, logicals match 0/1 and numeric spelling covers Calc en-US/cs-CZ and Excel with a decimal point. |

Other `IFS` and `SWITCH` calls use native coercion, including ambiguous, rewritten
or overlength spelling conversions. Unmapped omissions and unreduced ranges require
loss permission.

Default-calendar worksheet `INDEX` can feed `ABS` and scalar arithmetic from one sheet.
Scalars intersect the caller. A standalone `INDEX` argument in `SUM` reads columns,
counts logicals, skips text and retains errors. Positions truncate within signed bounds,
with zero or omission leaving an axis unrestricted. Cell/literal arithmetic coerces
numeric, logical, ISO date and clock text. Outside qualified selectors, Excel can choose
a different position for numeric text near integers.

Worksheet, defined and authored-array `OFFSET` accepts live names, nested `OFFSET`,
same-sheet ranges/intersections and reference-form `INDEX`, `IF` and `CHOOSE`.
`INDEX` also accepts same-sheet lists and two-argument row-vector selection.
Reference branches need scalar selectors and contiguous choices. `IF` can also
choose `#N/A`. Scalar or disjoint anchors require permission. Positions use Calc
near-integer rounding. Empty offsets default to zero, omitted or empty sizes use
anchor size and explicit sizes must round positive. Calc checks direct-reference
or literal coercion in reverse argument order.

Logical `OFFSET` array results become 1/0. Selected physical blanks can stay empty
in Calc and recalculate to zero in Excel. Authored-array `SUM` and `SUMPRODUCT`
count logicals, skip text, retain cell errors and give `#VALUE!` for invalid geometry.
Other array consumers or formulas needing multiple generated scopes require
permission. See [validation](#validation) for list sources.

### Finance

#### Scalar cash flow and depreciation

Default-calendar scalar finance functions accept one-sheet `INDEX` and intersect
selected rows, columns or areas at the caller. Multi-area choices require loss
permission.

| Functions | Inputs, defaults and errors |
| --- | --- |
| `FV`, `PV`, `PMT` | Scalar rate, periods and amounts. Balance and timing default to zero. Nonzero timing pays at period start. `PMT` needs positive periods. Undefined powers and out-of-range results give `#NUM!`. Direct multi-cell areas and reference operators require permission. |
| `IPMT`, `PPMT`, `ISPMT` | `IPMT`/`PPMT` accept fractional payment periods from one through the last payment, otherwise `#VALUE!`. `ISPMT` permits signed or fractional periods, uses full principal at period zero and gives `#NUM!` for zero total periods. |
| `SLN`, `SYD` | Signed and fractional lives and periods. `SLN` gives `#DIV/0!` at zero life. `SYD` gives `#NUM!` at 0 and −1. |
| `DB`, `DDB`, `VDB` | `DB` rounds the rate to three decimals, caps life at 1,200 and defaults to 12 first-year months. `DDB` defaults to factor 2 and accepts fractional periods within life and salvage. Empty options give `#VALUE!`. `VDB` accepts fractional lives and interval boundaries and negative salvage. Its defaults are factor 2 and straight-line switching. |
| `CUMIPMT`, `CUMPRINC` | Calc approximate floor on inclusive payment bounds. Positive rate and present value, timing 0 or 1. Blank cells supply zero. Empty arguments give `#VALUE!`. |
| `EFFECT`, `NOMINAL` | At least one period before approximate floor. `EFFECT` accepts a zero rate. `NOMINAL` needs a positive rate and gives `#VALUE!` for nonpositive rates. |
| `RRI`, `PDURATION` | `RRI` needs positive periods and nonzero starting value. Zero ending value yields −100%. Opposite signs require a whole reciprocal period count. `PDURATION` needs positive inputs and can return negative durations. |
| `NPER`, `RATE` | `PMT` cash flow and timing. `NPER` gives zero for equal and opposite balances and `#NUM!` for undefined growth. `RATE` uses its guess to select a root. Omission starts at 10% with retries, empties and blank cells start at zero. Nonpositive periods give `#VALUE!`, undefined rates and non-convergence give `#NUM!`. General `LET` composition requires permission. |

Whole-cell Calc `FV` accepts local vertical `IRR` with a live local guess, or
six-operand `RATE`, as the entire rate. Other operands are local cells or literals.
`SLN` and `SYD` intersect foreign rectangles, rows, columns or whole axes and give
`#VALUE!` on a miss before coercion. Matching `INDEX` slices work in `SUMPRODUCT`
and paired statistics, including in error handlers. Depreciation broadcasts singleton
axes and gives `#VALUE!` beyond shorter axes. Arithmetic with cells or numeric/error
literals crops unequal nonsingleton axes. Other array consumers require permission.
Excel can reject extreme numeric text.

#### Schedules and returns

| Function | Inputs, defaults and errors |
| --- | --- |
| `FVSCHEDULE` | Scalar rates, constant arrays, areas, intersections and `INDEX`. Ranges and arrays skip text, coerce logicals to 1/0 and give `#VALUE!` for errors. Scalars coerce and propagate errors. Explicit schedules allow up to 1,048,576 cells. Bare names, unreduced computed areas and unions require permission. |
| `IRR` | Areas, named sequences and `INDEX` over up to 1,048,576 positions. Skips blanks and text. One-cell names give `#VALUE!`. Guess selects a root within 20 iterations. Non-convergence gives `#NUM!`, including a diagnosed mapping from saved `Err:523`. |
| `MIRR` | Accepts arithmetic on literal arrays and counts zeros and logicals as periods. Errors propagate. Missing payment sign gives `#VALUE!`. Undefined discounts or fractional powers of negative ratios give `#NUM!`. Conditional and computed worksheet areas require permission. |
| `NPV` | Discounts from period one. Areas read by row and skip blanks and text. Constant arrays read by column. Each number or logical takes one period, including zero and false. Missing scalars count as zero and scalar text gives `#VALUE!`. Named areas and `INDEX` over explicit areas allow up to 1,048,576 cells. Larger explicit areas and computed intersections require permission. |
| `XNPV` | Equal schedules with at least two pairs. Text and blanks count as zero and logicals as 1/0. Rate errors propagate. Invalid schedules or discounts give `#VALUE!`. |
| `XIRR` | Both payment signs. Omitted or empty-text guesses use 10%, blank cells use zero. Invalid schedules and non-convergence give `#VALUE!`. Nested calls require permission. |

`IRR` and `MIRR` read by column. `XNPV` and `XIRR` pair payments by row, truncate dates
and use the first date and a 365-day year. Multi-sheet areas and unions require permission
in `IRR`, `NPV`, `XNPV` and `XIRR`. Excel uses modern arrays for `IRR`, `XNPV`
and `NPV`, which also uses `HSTACK`. Excel uses `REDUCE`/`LAMBDA` for `RATE` and
`XIRR`, which Calc recalculates natively.

### Scalar and text functions

Worksheet `LET` accepts one or two locals bound to `N(cell)`, numeric literals
or arithmetic over earlier locals. A direct `N(cell)` read is required. The body
uses numbers, locals and arithmetic. Other bindings, nesting and array contexts
require loss permission.

#### Text conversion

| Function | Inputs and limits |
| --- | --- |
| `VALUE` | Qualified en-US numbers, currency, percentages, dates and clocks at the default epoch, including the two-digit year window and array `MAP`. Excel gives `#NUM!` for nonzero subnormals. Editable text in names or validation, unions and multi-sheet references require permission. |
| `NUMBERVALUE` | Editable text and separators use Calc rules for omitted separators, pre-decimal grouping, XML whitespace and trailing percentages. Excel uses a native scalar for complete Calc calls with [qualified localized literal input and separators](#criteria-and-lookup-formulas) and text functions for other supported forms. Excel can round to 15 digits, flush subnormals or give `#VALUE!` for large values. Negative-zero literal caches require permission. Excel recalculates them as positive zero. |
| `DATEVALUE`, `TIMEVALUE` | Scalar dates, clocks and date-times with editor-local spellings. `DATEVALUE` requires the default epoch and a qualified null year. Its two-digit year window applies to short numeric and month-name dates. ISO text keeps its explicit year. `TIMEVALUE` requires default date settings. |
| `FIXED`, `DOLLAR` | Editable precision in −15…15 uses floor and defaults to two places. Empty `DOLLAR` precision gives zero. `FIXED` supports grouping and `DOLLAR` uses local currency and an en-US leading minus. Scaling overflow can give `#NUM!` and extreme currency can give `#VALUE!` in Excel. |

`TEXT` accepts editable worksheet scalars and literal pictures through 128 characters,
including eligible pictures chosen by `IF`, `IFERROR`, `IFNA` or `CHOOSE`.
Other pictures and arbitrary format text require loss permission.

| Picture | Supported forms |
| --- | --- |
| Number | Decimals, grouping, scaling, percentages, scientific notation, quoted affixes, sign and zero sections, and two-section negative thresholds. |
| Calendar | Default epoch, Gregorian cutover and qualified two-digit year window. Pictures include `yyyy-mm-dd`, `yyyy/mm/dd`, `dd.mm.yyyy`, `mm/dd/yyyy`, `dd/mm/yyyy`, `mm/dd/yy`, `dd/mm/yy`, `yy`, `yyyy`, `mmm`, `mmmm`, `ddd`, `dddd` and `NNNN`. Names and separators follow the editor. |
| Clock and elapsed time | Hours, minutes and seconds. AM/PM needs an hours field and one to nine fractional second digits need a seconds field. Standalone elapsed pictures display signed time, with `#FMT` above 4,294,967,295 seconds. Combined pictures allow a full-date prefix followed by a space or quoted/escaped `T`, and keep elapsed brackets visible. Date prefixes and potentially nonnumeric operands need the default epoch and qualified two-digit year window. |
| Mixed fractions | One to three `?` positions on each side of `# ?/?`, or a fixed denominator 1–9999 without leading zeros. Calc padding and rounding, with `#FMT` at magnitude ≥2³². Editable date-text coercion uses the clock profile's date settings. |

`COM.MICROSOFT.CONCAT` and `COM.MICROSOFT.TEXTJOIN` accept scalars and rectangles.
`CONCAT` reads rows, treats omissions as empty text and accepts over 253 arguments.
`TEXTJOIN` accepts a rectangular delimiter, scalar skip-empty flag and up to 252
text arguments. Whole-cell Calc calls with a literal delimiter and Boolean flag
keep direct local cells, ordered local ranges and literals live, with logicals as 1/0.
Other rectangles use native Boolean coercion. Unions, 3-D references and over-limit
multi-field translations require loss permission.

Whole-cell `IF` can choose eligible `TEXTJOIN` or literal text by testing a direct
local cell with `ISBLANK`, `ISERROR` or `ISNA`. `IFERROR` and `IFNA` take
an eligible `TEXTJOIN` primary and an eligible join or literal-text fallback.
A direct local fallback cell requires loss permission and keeps the native formula
because deletion and reopening can change its type. Combined formulas must fit
XLSX limits. Joins including `CONCATENATE` use editor coercion and text limits.
Qualified conditional offsets, joins, character-count reductions and `EXACT` stay live.

`ORG.LIBREOFFICE.REGEX` keeps worksheet text and match positions editable.
Supported patterns include literals, set operations, common Unicode properties,
groups, alternatives, quantifiers and anchors. Numbered or named replacement captures
are supported. Scalar conditionals can select authored patterns and replacements.
A standalone literal consuming pattern with direct subject and occurrence
cells and an optional literal replacement checks the raw occurrence against
0–2,147,483,647 before truncating toward zero. Standalone calls on a direct
subject cell with bare `^`, `\A`, `\z`, `$` or `\Z` accept a live occurrence
or `g` flag cell and optional plain literal replacement. The first three also
accept literal `g` with replacement or a literal second occurrence, which leaves
the subject unchanged on replacement and gives `#N/A` on extraction. `$` and `\Z` also
match before a final terminator, counting CRLF as one. Outside these anchor cases,
later occurrences need a qualified consuming or empty pattern. Unsupported syntax
or excessive nesting, pattern or replacement bounds require permission. Calc can
drop rich-text LF/CRLF on XLSX import while retaining formula-produced line breaks.

| Function | Character rules |
| --- | --- |
| `CLEAN` | Removes controls and unassigned Unicode characters. Blank → empty text, logical → 1/0 as text. Errors propagate. Unicode assignments and decimal separators follow the editor. |
| `CHAR`, `CODE` | Calc UTF-8 rules. `CHAR` truncates [0, 256) to bytes and maps bytes above 127 to U+FFFD. `CODE` reads the first encoded byte of the leading UTF-16 unit. Empty text and surrogates give zero. |
| `UNICHAR`, `UNICODE` | Retain NUL, noncharacters and isolated surrogates where applicable. `UNICODE` reads the first code point, with logicals as 1/0. A generated sheet preserves normal finite-number leading-digit rounding. Subnormals use the editor decoder. |

Text parsers, regex matching and qualified character functions can require Microsoft 365
regex, text or array functions in Excel. Variable-denominator fraction pictures need
Microsoft 365 array functions. Explicit character-function areas and unions require
permission. Under default date settings, `CLEAN` and `UNICHAR` accept
worksheet `INDEX` with live scalar selectors. Zero intersects the caller.

#### Numerals and radices

`ROMAN`, `ARABIC`, `DECIMAL` and `BASE` intersect scalar worksheet references and
support qualified elementwise reductions. Explicit reference operators and multi-sheet
ranges require permission. Defined and validation formulas also require permission
except for `ROMAN`.

| Function | Rules |
| --- | --- |
| `ROMAN` | 0–3999 in modes 0–4. Zero gives empty text and omitted or blank mode uses zero. Calc approximation and coercion include logical modes and ISO dates at the default epoch. |
| `ARABIC` | Case-insensitive Calc ASCII numerals for 0–3999. Blank or empty text gives zero. Invalid numerals, numbers and logicals give `#VALUE!`. |
| `DECIMAL` | Case-insensitive ASCII in bases 2–36, with leading spaces/tabs and qualified hexadecimal or binary affixes. Blank or empty text gives zero. Invalid digits give `#VALUE!`. Large values depend on editor binary64 precision. |
| `BASE` | Zero-padded nonnegative numbers in bases 2–36 with Calc approximate floor. Excel preserves unsigned integers below `2^64`. Wider numbers or arrays use `SCAN`/`MAP`. Literal widths above 32,767 producing text require permission. Edited widths beyond that give `#VALUE!`. |
| Signed radix conversions | At most ten ASCII binary, octal or hexadecimal digits with two’s-complement signs. Truncated width 1–10. Empty text omits width, blank width cells give `#VALUE!`. Calc floors negative `DEC2HEX` fractions. Worksheet intersection and elementwise constant arrays are supported with scalar widths. |

Signed radix conversions include `BIN2DEC`, `BIN2HEX`, `BIN2OCT`, `DEC2BIN`,
`DEC2HEX`, `DEC2OCT`, `HEX2BIN`, `HEX2DEC`, `HEX2OCT`, `OCT2BIN`, `OCT2DEC`
and `OCT2HEX`.

#### Type and reference tests

With a LibreOffice generator tag, standalone scalar `ISNUMBER` on a live cell
recognizes numbers and logicals. A whole-cell `IF` can select literals, direct cells,
cell negation or the tested cell times a numeric literal.

Standalone Calc `COUNT` counts numbers and logicals in direct local cells and
ordered local ranges. Separate arguments and `~` members count repeats and overlaps.
Deleting a whole union member resets the count to zero.

| Whole-cell `COUNT` use | Supported composition |
| --- | --- |
| Arithmetic and comparison | Negation, or `+`, `-`, `*` and `/` with a numeric literal or between two local union counts. Compare two local unions or a direct count and a nonnegative integer through 2⁵³ in either order. |
| `IF` on a comparison | One direct-reference or union count permits literals, direct cells or literal errors. Separate arguments and two-union comparisons qualify with text literals or Boolean literals. |
| `NOT`, `N`, `AND`, `OR` | Negate or convert a two-union comparison to 1/0. `AND`/`OR` take two such comparisons. Their `IF` arms can be matching literal types, text paired with `NA()` or 1/0, or a number paired with direct local `N(cell)`. |

The selected arm supplies any error, including `#REF!` from deleted `N(cell)`.
Excel drops deleted separate COUNT arguments immediately. Calc shows `#REF!`
until reopen, when numeric or live arms can display as logical. With permission,
`IFERROR` can wrap separate direct local references with a text or signed numeric
fallback. Excel can count surviving arguments where Calc selects the fallback.
Overlength conversions can keep native `COUNT` with permission.

| Function | Conversion and limits |
| --- | --- |
| `XOR` | True for an odd number of nonzero numbers or true logicals. Ranges, names and union members skip blanks and text. Direct or array text and no usable operands give `#VALUE!`. Omissions are false. Arithmetic intersects the caller. |
| `TYPE` | Number 1, text 2, logical 4, error 16 and array 64. Qualified formulas use evaluated types, with 8 for successful scalar computed-pattern `XLOOKUP` references. Calc can report imported logicals as 8 or repeat array codes in `SUMPRODUCT`. Scalar intersection misses give `#VALUE!`. Unions and multi-sheet areas require permission. |
| `N`, `T` | `N` maps logicals to 1/0 and text/blanks to zero. `T` keeps text and gives empty text for other non-error values. Both propagate errors. Explicit multi-cell areas and reference operators require permission. |
| `ISFORMULA`, `ISREF` | Qualified reference expressions and names, including error cells. `ISFORMULA` accepts a single-cell selection and false on invalid selections. `ISREF` also accepts ranges and unions. Default-calendar worksheet `INDEX` can use live scalar positions. `ISFORMULA` intersects at zero positions. |
| `ERROR.TYPE` | Classifies the seven standard errors, otherwise `#N/A`. Whole-cell `SQRT`, `LN`, `LOG10` and `LOG` keep Calc’s `#N/A` domain error directly or in one `IFNA` with a literal/error fallback. In two-argument `LOG`, a first-operand error literal beats a computed base error. Explicit multi-cell areas, unions and `ORG.OPENOFFICE.ERRORTYPE` require permission. |

Within `ERROR.TYPE`, selected math over direct cells and qualified constants
can use lazy [scalar branches](#formulas-and-names). Classified fallbacks need a
direct-cell or constant `CHOOSE` selector or `IFNA` primary. `SWITCH` uses numeric
literal keys and a direct-cell or constant selector. `IFS` accepts one live
direct-cell condition with direct math arms and an optional `TRUE()` fallback.

Saved `[#REF!]` references and `#REF!` literals keep their errors through handlers.
Geometry queries give Calc `Err:504` and Excel `#VALUE!`. Absent sheets give
`#REF!` for cells and `#NAME?` for ranges. `OFFSET` checks position or size first.
`IFERROR` catches calculated errors and passes through a selected absent cell reference.
In a union the selected absent operand gives a catchable error. `SUM` qualifies
one `IF` between single cells inside a union, with at most one absent. Scalar
comparisons or literal logical/error conditions qualify. Type tests on a live
cell also work for two live arms. Bare cell conditions with an absent arm require
permission for editor coercion differences.

| Complete reference argument | Result |
| --- | --- |
| `:` | Outermost live endpoints across sheets and all endpoints in a list |
| `!` | All nonempty pairs from intersecting bracketed references or qualified selectors. Empty → `#NULL!`. Native 3-D grid intersections require permission. |
| `~` | All areas across sheets, including repeats and overlaps |

`SHEET` indexes the current sheet, first referenced sheet or a case-insensitive
name. `SHEETS` counts authored sheets, including Calc multi-argument spans with
repeats and overlaps. Both skip generated tabs and follow sheet moves. Invalid types,
missing names or multiple surviving areas give `#VALUE!`. `AREAS` counts a 3-D
range as one, gives `#VALUE!` for scalars and requires permission for named inputs.

`CELL`, `AREAS`, `SHEET`, `SHEETS`, fixed `OFFSET` and qualified `INDEX`
keep resolved union errors. Scalar handlers can choose references. Array error tests
and unknown extents require permission. On absent or failed `OFFSET` anchors,
scalar `IF` positions and sizes can select bounded integers or explicit errors.
`ERROR.TYPE` can classify that result, including one qualified `IFNA`. Raw cell positions,
live fallback cells, classifier arithmetic and live geometry with an absent endpoint
require permission.

`CELL` accepts literal `COL`, `ROW`, `SHEET`, `ADDRESS`, `CONTENTS` and `TYPE`.
It reads the top-left cell of a single-sheet reference, fixed range name or qualified
reference selector. `ADDRESS` returns absolute A1 text with rename-aware qualifiers.
`CONTENTS` returns blanks and logicals numerically. `TYPE` gives `b` for blanks,
`l` for text including empty strings and `v` for numbers, logicals, errors, self
references and omission. Omitted position or `ADDRESS` uses the caller, explicit
empty gives `#REF!`. Omitted `CONTENTS` is circular and requires permission, as do
unsupported properties. Invalid selectors propagate errors.

#### Arithmetic and rounding

Live recalculation uses `LET`. Direct transpose dimensions and fixed scalar matrix
calculations can use simpler formulas in names and validation bounds. Scalar-only
functions require loss permission for unreduced ranges.

| Functions | Rules |
| --- | --- |
| `BITAND`, `BITOR`, `BITXOR`, `BITLSHIFT`, `BITRSHIFT` | Floor scalars. Masks and shift inputs must round to unsigned 48-bit integers. Negative counts reverse direction. Wide right shifts clear the value. Left shifts scale by a power of two within editor limits. |
| `COT`, `CSC`, `SEC` | Scalar radians, including reduction near poles. Magnitude above 2⁶⁴ gives `#VALUE!`. `COT` and `CSC` give `#NUM!` at zero. |
| `ACOT`, `DEGREES`, `RADIANS`, hyperbolic functions | Scalar editor precision and coercion. `ACOT` returns principal radians. `COTH`, `SECH` and `CSCH` use reciprocal hyperbolics. `COTH` and `CSCH` give numeric errors at zero. |
| `DELTA`, `GESTEP` | Numeric equality or threshold test. Omitted or empty-text second operands use zero. |
| `EVEN`, `ODD`, `ISEVEN`, `ISODD` | Round near integers away from zero for `EVEN` and `ODD`, coerce numeric/logical text and use zero for blanks. Predicates accept numbers and logicals, with errors for text and blank references. Scalar errors propagate. Default-calendar worksheet `INDEX` can select cells or calculations over a single range and intersect at zero positions. |
| `QUOTIENT`, `MROUND` | Two scalars, with near-integer truncation or Calc decimal midpoint and opposite-sign rules. Blanks use zero. Formula-empty text, overflow and valid division by zero give `#VALUE!`. Valid zero multiples give zero. Calc can reorder errors through imported reference selectors. |
| `MOD` | Approximate floor and subtraction preserve divisor sign. Zero divisor gives `#DIV/0!`. Non-finite or out-of-range results give `#VALUE!`. Blanks and empty slots give zero. Worksheet intersection and elementwise `SUMPRODUCT` qualify. |
| `GCD`, `LCM` | Live scalars, ranges, unions, names and integer constant arrays. Range text and blanks are skipped. Scalar omissions supply zero. Negatives give `#VALUE!`. `LCM` divides before multiplying and rounds intermediates at editor precision. |
| `SQRT`, `LN`, `LOG10`, `LOG`, `ASIN`, `ACOS`, `EXP` | Calc scalar coercion and intersection, including elementwise `SUMPRODUCT`. Blanks and empty literal cells supply zero. Formula-empty text, negative square roots, nonpositive logarithm inputs and invalid bases give `#VALUE!` outside the qualified [domain error profile](#type-and-reference-tests). `LOG` defaults to base ten and explicit empty arguments supply zero. |
| `FACT`, `FACTDOUBLE` | Near-integer approximation of a scalar. Rounded values above 170 or 300, respectively, give `#VALUE!`. `FACT` rejects negatives. |
| `COMBIN`, `COMBINA`, `PERMUT` | Calc approximate floor. Oversized selections fail, including `COMBINA`. `COMBINA(0;0)` gives zero. |
| `PERMUTATIONA` | Approximate floor on both operands. Negative inputs give `#VALUE!`, zero selections give one. In `SUMPRODUCT`, paired statistics and supported matrices, singleton axes broadcast and missing positions give `#VALUE!`. |
| `MULTINOMIAL` | Scalars, rectangles and constant arrays. First operand uses Calc’s signed 32-bit coercion and later operands round separately. Unions and 3-D ranges require loss permission. |

Directed rounding uses Calc near-integer approximation. Operand signs govern even
when their product underflows.

| Function | Sign and mode |
| --- | --- |
| `CEILING`, `FLOOR` | OpenFormula sign constraint and significance default one. Explicit zero yields zero for valid operands. Mode changes negative rounding direction. |
| `CEILING.MATH`, `FLOOR.MATH` and Microsoft aliases | Ignore significance sign and accept mode. |
| `CEILING.PRECISE`, `FLOOR.PRECISE`, `ISO.CEILING` and Microsoft aliases | Absolute significance and mathematical direction. |
| `COM.MICROSOFT.CEILING`, `COM.MICROSOFT.FLOOR` | Legacy two-argument rules allow positive significance for negative inputs. Legacy `FLOOR` with zero significance and a nonzero value gives `#VALUE!`. |

`POWER` and `^` preserve grouping and Calc scalar coercion. Retained scalar text
uses the calculation locale. Eager concatenation and a positive literal outer
exponent can share the binding. Scalar `CHOOSE` can select two to thirty positive
normal literal bases and direct local exponents before coercion, with a local selector.
Zero to zero gives one. Negative bases accept integers and approximate reciprocals of
odd integers. Matrix powers broadcast singleton axes and crop unequal axes. Odd roots
need one matrix operand. Excel gives `#NUM!` when nonzero bases and exponents underflow
its normal range. Editors can differ near numeric limits and for subnormals.

`MUNIT` accepts a scalar dimension with Calc coercion and approximate floor.
Determinants, inverses and products accept numbers and logicals. Text and blanks
give `#VALUE!`. Computed matrices use worksheet arrays. Names and validation
bounds accept fixed scalars. `MDETERM` and `MINVERSE` require square matrices
and computed matrices cannot share a scalar formula with implicitly intersected ranges or names.
Near-singular determinants can vary by editor. `MINVERSE` retains matrix results for
array consumers or fixed result ranges. A zero determinant gives `#VALUE!`. `MMULT` preserves expression errors, gives
`#VALUE!` for mismatched dimensions and propagates matrix-cell errors by position.

Matrix `PERMUT` uses `PERMUTATIONA` shape and Calc multiplication order in
`SUMPRODUCT` and paired statistics. Overflow gives `#NUM!`. Live products keep
factors, grouping, errors and overlapping positions. Products of three or more
calls also accept `INDEX` over a rectangle with in-range literal positions.

Array selection and reshaping require permission when a physical blank becomes
empty text, including filter fallbacks. Literal flattening modes can drop blanks.
Sorts require permission for possible text or error keys, physical result blanks or
some singleton type queries. Expansion, flattening and wrapping keep caches for
grid-ending controls in arrays and constructed controls with an implicit range
intersection outside arrays.

| Function | Selection and result rules |
| --- | --- |
| `TRANSPOSE` | Strict mode accepts known value-producing operands and direct dimension queries. Array results can conflict with neighboring implicit intersections. |
| `COM.MICROSOFT.FILTER` | Positive numbers or true select a row or column. Text and errors give errors. Fallbacks take values or arrays. Whole-cell `COUNT(FILTER(...))` and `SUM(FILTER(...))` also allow blanks with distinct, fixed, row-aligned local data and mask columns and numeric literal fallback. |
| `COM.MICROSOFT.SEQUENCE` | Row-major progression with live scalar dimensions, start and step. Valid omitted or empty slots use one. Dimensions use approximate floor and grid limits. Fixed results retain their rectangle. |
| `COM.MICROSOFT.SORT`, `COM.MICROSOFT.SORTBY` | Live fields or row/column keys with stable ties. In `SORT`, the first field occurrence sets its order. Strict mode accepts qualified numeric/logical fields with companion text for `SORT`, and numeric/logical constant keys and qualified type predicates for `SORTBY`. Matrix orders require permission. |
| `COM.MICROSOFT.UNIQUE` | Live scalar flags select first or only unique rows or columns. Strict mode accepts qualified numeric, logical and simple text keys. Physical blanks, locale-sensitive keys and matrix flags require permission. |
| `COM.MICROSOFT.TAKE`, `COM.MICROSOFT.DROP` | Positive scalar counts start at the beginning, negative at the end and omission keeps the axis. The qualified editable two-cell row-count case requires loss permission, a whole-cell Calc 4×3 array over a fixed local 4×3 reference plus zero, a fixed local two-row count range and column count one. XLSX can exclude cells inserted between the counts. Other multi-cell counts keep caches. |
| `COM.MICROSOFT.CHOOSEROWS`, `COM.MICROSOFT.CHOOSECOLS` | Signed scalar or rectangular indexes select, reorder or repeat axes. Matrices read down selector columns. |
| `COM.MICROSOFT.EXPAND` | Live padding and dimensions, with dimension arrays read per output. Omitted axes keep size. |
| `COM.MICROSOFT.HSTACK`, `COM.MICROSOFT.VSTACK` | Append live values and areas. Unequal inputs leave `#N/A` gaps. Referenced errors retain position. |
| `COM.MICROSOFT.TOCOL`, `COM.MICROSOFT.TOROW` | Live row/column order and ignore flags, including per-output flags. Can drop physical blanks and errors separately or together. Formula-empty text stays. Empty selections give `#N/A`. The unfiltered vector must fit its XLSX axis. |
| `COM.MICROSOFT.WRAPCOLS`, `COM.MICROSOFT.WRAPROWS` | Live count and padding, with arrays read per output. Count can exceed vector length. Omitted padding gives `#N/A`, explicit empty gives zero. |
| `COM.MICROSOFT.TEXTBEFORE`, `COM.MICROSOFT.TEXTAFTER` | Live delimiters use column order for ties. Negative instances count backward through forward matches. Case, end matching and fallback stay live. Other operands are scalar. |
| `COM.MICROSOFT.TEXTSPLIT` | Splits rows, then columns. Live delimiter rectangles use column order for ties. Text, modes and padding are scalar. Uneven rows take supplied text padding or `#N/A`. Intermediate arrays and formulas must fit XLSX limits. |

#### Product sums and subtotals

`SUMPRODUCT` reads each computed operand once and sums products at matching positions.
Unequal dimensions give `#VALUE!`. Logicals count as 1/0, blanks and text as zero,
and errors propagate even beside zero. Depreciation slices skip positions with text
and any partner error at those positions. Arithmetic and comparisons broadcast
scalars. Rectangular constants must fit formula and argument limits. Calc can reject
wide compound formulas with multiple generated scopes. A literal in an outer
`SUMPRODUCT` can keep a wide call in literal addition or a scalar `IF` true arm
with a numeric literal or qualified error alternative.

`SUBTOTAL` accepts literal codes 1–11 and 101–111 over explicit same-sheet ranges.
Both skip mapped filter hides and nested subtotals. Codes 101–111 also skip manual
hides. XLSX can lose the filter/manual distinction for codes 1–11. Manual hides
inside an AutoFilter or filter hides outside it keep the saved value with permission.

`COM.MICROSOFT.AGGREGATE` accepts literal codes and options over one ordered
local rectangle in explicit range syntax, including identical endpoints. COUNT (2),
COUNTA (3) and SUM (9) support options 0–7. Excel reduces in column order and counts logicals
as 1/0 in numeric reductions. Single-cell `INDEX` ranges retain visibility and
nested exclusions. A manual hide inside a filter can affect Excel’s upstream `SUBTOTAL`.

The complete option-6 scalar forms below handle up to 1,048,576 positions, count
logicals as 1/0, include hidden and nested entries and skip errors. Excel can flush
subnormals. Growth above the limit gives `#VALUE!` unless noted.

| Code | Result and inputs |
| --- | --- |
| AVERAGE (1) | Column-order compensation and Calc final cancellation. Empty → `#DIV/0!`. |
| MAX (4), MIN (5) | Empty → zero. |
| STDEV (7), STDEVP (8), VAR (10), VARP (11) | Compensated mean and approximate subtraction before squaring. Sample needs two values, population one, otherwise `#DIV/0!`. Excel retains normal results with subnormal squares. Beyond the limit, Calc still reduces and Excel gives `#NUM!` when enough values qualify. Full range deletion retains `#REF!` after reopening. |
| MEDIAN (12), MODE (13) | Median averages the two centers for even samples. Mode takes the smallest tie. Empty median or no repeated mode gives `#VALUE!`. Full mode-range deletion retains `#REF!` after reopening. |
| LARGE (14), SMALL (15) | Direct local rank and propagated errors. Invalid or empty rank gives `#VALUE!`. Calc rounds positive ranks up for LARGE and down for SMALL after integer approximation. |
| QUARTILE.INC (17) | Literal integer 0–4, direct local selector or that cell plus zero. Live selectors use approximate floor. Empty sample gives `#VALUE!`. |
| QUARTILE.EXC (19) | Live literals, direct cells, `cell+0` and `IF(ISBLANK(cell), number, cell)`. Approximate floor before the 1–3 check. Selector errors precede a deleted sample. |
| PERCENTILE.INC (16), PERCENTILE.EXC (18) | Live scalar selectors, including arithmetic and blank-cell conditionals. Selector errors precede range reads. INC includes 0 and 1. EXC requires an interior percentile and rank within the sample. With one position, only 0.5 qualifies. |

Quartile 2 gives the median. Other quartiles and percentiles interpolate adjacent
ranks. With a saved `[#REF!]` sample, either percentile and QUARTILE.EXC accept
a direct local cell, numeric literal or `NA()`. QUARTILE.EXC also accepts a cell
plus zero. Invalid numeric selectors give an argument error. QUARTILE.INC otherwise
reports the broken reference. After live deletion, XLSX can retain a selector error
where reopened ODS reports the reference error. Other codes, bare or computed data,
multiple areas, defined expressions, validation and authored arrays require permission.

### Statistical formulas

`FREQUENCY` accepts fixed rectangles and bracketed lists with repeats and
cross-sheet areas. Inclusive column bins preserve order and an overflow count.
The first duplicate receives the boundary count and empty bins return one count.
References skip blanks and text, count logicals as 1/0, and prioritize bin errors.
Oversized lists, standalone horizontal bins, 3-D areas, computed list members,
defined expressions and validation require permission.

Calc approximate floor applies to chi-square, t and F degrees of freedom and
Poisson, binomial, negative binomial and hypergeometric counts. Excel can differ
or give `#NUM!` at large counts. Chi-square and F quantiles preserve extreme tails
and accept [0, 1) on the left and (0, 1] on the right, returning zero at the included
endpoint. `NORMDIST`, `POISSON`, `EXPONDIST`, `BETADIST`, `GAMMADIST` and
`CHISQDIST` default to cumulative. An empty flag selects density or mass in the
first four. The modern dotted names below use the `COM.MICROSOFT.` prefix, except `BINOM.DIST.RANGE`.

| Family | Functions, domains and limits |
| --- | --- |
| Normal | `NORMDIST`, `NORMINV`, `STANDARDIZE`, `LEGACY.NORMSDIST`, `LEGACY.NORMSINV`, `NORM.DIST`, `NORM.INV`, `NORM.S.DIST` and `NORM.S.INV` cover density, cumulative probability, quantiles and standard scores. `PHI` and `GAUSS` yield zero density and signed half-probabilities for very large finite inputs. |
| Lognormal | `LOGNORMDIST`/`LOGINV` and `LOGNORM.DIST`/`LOGNORM.INV` default mean to zero and deviation to one. Empty deviation means zero. Nonpositive inputs give cumulative zero or density `#NUM!`. Inverse probability must be in (0, 1). |
| Counts | `POISSON`/`POISSON.DIST` need a nonnegative count and positive mean. `BINOMDIST`/`BINOM.DIST` need successes in [0, trials] and probability in [0, 1]. `BINOM.DIST.RANGE` uses native mass over one count or an inclusive interval. Empty upper bound is zero and Calc can fail to import it. `CRITBINOM`/`BINOM.INV` choose the first count meeting the threshold. Zero trials or zero probability gives zero. Other endpoints give the trial count. |
| Other counts | Legacy `NEGBINOMDIST` permits signed counts summing above one. The four-argument `NEGBINOM.DIST` needs nonnegative failures and positive successes. Excel can retain small probabilities that Calc rounds to zero. `HYPGEOMDIST`/`HYPGEOM.DIST` accept a fifth cumulative flag, optional for the legacy spelling, and give zero mass for valid impossible outcomes. Large-population fallback covers groups or complements up to 512. Array `MAP` can give `#NAME?` in Calc. |
| Weibull, exponential | `WEIBULL`/`WEIBULL.DIST` require input ≥0 and positive shape and scale. At zero, density is `1/scale` for shape 1, zero above 1 and `#NUM!` below 1. `EXPONDIST`/`EXPON.DIST` require positive rate and return zero at negative inputs. |
| Gamma | `GAMMA` accepts positives and negative nonintegers. `GAMMALN`/`GAMMALN.PRECISE` require positives. `GAMMADIST`/`GAMMA.DIST` need positive shape and scale. Negative inputs give zero in OpenFormula and `#NUM!` in the Microsoft spelling. At zero, density with shape <1 gives `#DIV/0!`. `GAMMAINV`/`GAMMA.INV` need positive shape and scale and probability [0, 1). Nonpositive shape or scale gives `#NUM!`. The normal approximation starts at shape 8,192. |
| Error and correlation transforms | `ERF`, `ERFC`, `ERF.PRECISE` and `ERFC.PRECISE` preserve narrow intervals and same-sign tails. A second `ERF` argument supplies a signed interval endpoint. Empty or omitted gives one-argument behavior. `FISHER` on (−1, 1) and `FISHERINV` on finite inputs act pointwise in authored arrays. |
| Chi-square | `CHISQDIST`/`CHISQ.DIST` give left tail or density, with zero at the origin. Negative inputs give zero in OpenFormula and `#NUM!` for Microsoft, which caps degrees of freedom at 10¹⁰. `LEGACY.CHIDIST`/`CHISQ.DIST.RT` give right tails. The legacy form gives one for nonpositive inputs, Microsoft gives `#NUM!` for negatives. `CHISQINV`, `LEGACY.CHIINV`, `CHISQ.INV`, `CHISQ.INV.RT` use a normal-quantile expansion from 16,384 degrees. |
| Student’s t | `LEGACY.TDIST`, `T.DIST`, `T.DIST.RT`, `T.DIST.2T` give density or tails. Modern left/right forms accept signed inputs. Legacy and two-tailed forms require nonnegative inputs. `TINV`, `T.INV`, `T.INV.2T` accept probability (0, 1), with zero at one for two-tailed inverses. |
| F | `FDIST`, `LEGACY.FDIST`, `F.DIST`, `F.DIST.RT`, `FINV`, `LEGACY.FINV`, `F.INV` and `F.INV.RT` use each floored degree in [1, 10¹⁰). Omitted or empty distribution selector uses cumulative. Negative inputs give zero for `FDIST` and `#NUM!` otherwise. Pointwise tails require qualified worksheet arrays. |
| Beta | Positive shapes and increasing bounds, default [0, 1]. `BETADIST` zeros density and saturates cumulative probability out of bounds. `BETA.DIST` gives `#NUM!`. `BETAINV`/`BETA.INV` accept [0, 1] and return the authored bounds at the endpoints. |
| Confidence margins | `CONFIDENCE`, `CONFIDENCE.NORM`, `CONFIDENCE.T` need alpha in (0, 1), positive deviation and floored sample size at least one. Student’s t at size one gives `#DIV/0!`. |

Excel numeric aggregates generally skip referenced blanks, text and logicals,
coerce direct logicals and numeric text, and propagate errors. A-functions skip
blanks, count text as 0 and logicals as 1/0. Direct areas and unions used as
scalar selectors require permission. Sample functions below accept ranges,
rectangular constants and separate sample areas where qualified. `MODE`,
`PERCENTRANK`, `GEOMEAN` and `HARMEAN` require permission for 3-D samples and
embedded unions. Saved caches survive. On recalculation, editors can differ
on referenced logicals, scalar numeric text, empty samples, invalid ranks,
large midpoints and zero spread.

| Functions | Sample and selector rules |
| --- | --- |
| `MEDIAN`, `SMALL`, `LARGE` | `MEDIAN` needs a nonempty argument. `SMALL` and `LARGE` need a sample and scalar rank, including a qualified reduction. `SMALL` floors rank and `LARGE` rounds away from zero. Empty numeric samples or invalid ranks give `#NUM!` in Excel. Calc can give `#VALUE!` for invalid ranks. |
| `MODE` | Skips range, name, array and union text/blanks, counts logicals as 1/0 and omissions as zero. Direct text gives `#VALUE!`. Live reduction via `MODE.MULT` takes the smallest tied mode or gives `#N/A` without repeats. |
| `COM.MICROSOFT.MODE.SNGL`, `COM.MICROSOFT.MODE.MULT` | One explicit local column including a relative singleton range. `MODE.SNGL` keeps an editable one-cell array alone, plus a numeric literal or in `IFERROR` with finite numeric fallback. `MODE.MULT` keeps a bounded vertical authored array. Ties follow first occurrence. One mode fills the block, unused rows after several show `#N/A`. Both propagate the first sample error and give `#VALUE!` without repeats. |
| Percentiles, quartiles and ranks | `PERCENTILE`, `QUARTILE`, `PERCENTILE.INC`, `PERCENTILE.EXC`, `QUARTILE.INC` and `QUARTILE.EXC` use scalar selectors, with quartile floor. `RANK`, `RANK.EQ` and `RANK.AVG` default to descending, with average ties only in `RANK.AVG`. `PERCENTRANK`, `PERCENTRANK.INC` and `PERCENTRANK.EXC` interpolate distinct neighbors, use the first exact tie and return 1 for a matching singleton. Precision defaults to three significant digits, otherwise floor and require ≥1. |
| `GEOMEAN`, `HARMEAN`, `TRIMMEAN` | Geometric/harmonic means need at least one number, check errors before domain, and reject direct text. Geometric accepts zero, harmonic needs positive samples. `TRIMMEAN` validates [0, 1) before trimming equally across the sample, including contiguous sheet spans. Oversized stacks and 3-D union members require permission. |
| Deviations and spread | `STDEV`/`VAR` use n−1 for at least two numbers, `STDEVP`/`VARP` use n for at least one and give zero for a singleton. `AVEDEV` and `DEVSQ` use population coercion and give zero for a singleton. `STDEVA`, `STDEVPA`, `VARA`, `VARPA`, `AVERAGEA`, `MINA`, `MAXA` use A-function coercion. |
| `SKEW`, `SKEWP`, `KURT` | Skewness needs at least three numbers, kurtosis four. `SKEWP` maps to `SKEW.P`. Excel gives `#DIV/0!` for too few numbers or zero spread. |

Paired statistics and t, F and chi-square tests require permission for explicit
unions and sheet spans. Regression and correlation shape mismatches usually give
`#N/A`, while depreciation slices and `SUMX` give `#VALUE!`. `SUMX` accepts
rectangular constants. Depreciation slices, `SUMX2MY2` and `SUMX2PY2` skip
blank/text pairs and count logicals as 1/0. `SUMXMY2` uses editor numeric-text coercion.

| Functions | Sample and error rules |
| --- | --- |
| `CORREL`, `PEARSON`, `COVAR`, `SLOPE`, `INTERCEPT`, `RSQ`, `FORECAST`, `STEYX` | Matching dimensions. `FORECAST` needs a scalar prediction. Live depreciation slices give `#VALUE!` for empty samples or fewer than three `STEYX` pairs. |
| `PROB` | With permission, complete Calc worksheet calls use equal-height explicit local columns and inclusive local-cell or literal bounds. Reversed bounds are ordered and omitted upper means exact. Invalid entries map Calc `Err:502` to Excel `#VALUE!`. Near-limit sums depend on editor arithmetic. |
| `TREND`, `GROWTH` | With permission, one scalar prediction over matching local columns, or an authored array over direct local ranges. One predictor accepts either prediction axis and defaults to `1..n`. Multiple predictors need matching training/prediction dimensions, up to 64 predictors. Omitted predictions reuse training data. Intercept is omitted or a literal logical. Singular fits, logical/error inputs and deletions vary. Excel retains `#REF!` on deletion where reopened Calc can report `Err:502` or `Err:504`. |
| `LINEST`, `LOGEST` | With permission, an authored coefficient row or exact five-row statistics block with `TRUE()`. Up to 64 coefficients in reverse predictor order, then the constant. Direct local response and predictor ranges match observations. Omitted or empty predictor uses `1..n`. Intercept defaults to `TRUE()`. Fit and deletion errors vary. |
| `TTEST`/`T.TEST`, `FTEST`/`F.TEST` | T accepts paired, pooled or Welch tests with approximate floor for selectors. Paired ranges skip missing members and partner errors. F samples independent rectangles and requires at least two values and positive variance each, otherwise `#VALUE!`. Variance overflow gives `#NUM!`. |
| `LEGACY.CHITEST`/`CHISQ.TEST` | Right tail over matching actual/expected rectangles, with degrees set by shape. Skip blank pairs and count logicals as 1/0. Text gives `#VALUE!`, zero expected gives `#DIV/0!`. Finite statistics yield zero on probability underflow. |
| `ZTEST`/`Z.TEST` | Upper tail for at least two numbers, counting every union occurrence. Omitted deviation uses the positive sample estimate. Empty or nonpositive supplied deviation gives `#VALUE!`. Direct and absolute named spans follow sheet changes. Excel requires three-dimensional `HSTACK`. |

T, F and Z skip text and blanks and count logicals as 1/0. Z preserves small
upper tails and cancellation remainders for wide values. Excel rounds subnormal
worksheet values to zero. Array and formula limits can affect rounding.

### Calendar and duration formulas

Clock/calendar extraction and `DATE` use live scalars. Blanks supply zero and
logicals 1/0. Empty text and errors propagate, and text follows editor locale.
Multi-cell and whole-axis operands need loss permission.

Calendar formulas use epoch 1899-12-30 and Gregorian years 1–9999 within the
bounds below. Other epochs require omission. Truncation is toward zero. `DAYS`
and extraction need the default null year. `DATEDIF`, `DAYS360`, `YEARFRAC`,
business-day, month-shift and Calc add-in functions apart from `EASTERSUNDAY`
need it for possible text. See the [calendar dependency guard](#calendar-and-number-formats)
for early dates.

| Function | Mapping and bounds |
| --- | --- |
| `TIME` | `hours/24 + minutes/1440 + seconds/86400` without wrapping or truncating fractional, negative or multi-day inputs. |
| `HOUR`, `MINUTE`, `SECOND` | `HOUR` reads hours 0–23 from the fractional day, with ISO fractional seconds kept within the hour. Minute and second use nearest-second rounding with ties away from zero, including large serials and ISO inputs. |
| `DATE` | Truncates fields and rolls months and days. Outside 1582-10-15–9999-12-31 gives `#VALUE!`. Years 0–99 use window 1930–2029 or an explicit positive null year through 9999. |
| `TODAY()`, `NOW()` | Live local date or date and time. |
| Calc `EASTERSUNDAY`, `ORG.OPENOFFICE.EASTERSUNDAY` | Gregorian Easter for 1583–9956. Integer coercion with the saved null-year window for 0–99. Excel can show negative dates numerically. |
| `DAYS`, `DATEDIF` | `DAYS` subtracts fractional serials with Gregorian `DATEVALUE` text rules. `DATEDIF` floors serials and accepts `d`, `m`, `y`, `md`, `ym`, `yd` case-insensitively. Anniversaries roll excess days into the next month. Day counts accept signed 32-bit serials. Reversed dates give `#VALUE!`. |
| `DAYS360`, `YEARFRAC` | `DAYS360` truncates serials. Omitted or false uses directional U.S. counting with its starting February month-end rule. True uses European counting and caps both days at 30. `YEARFRAC` takes either interval order. Basis 0 uses U.S. 30/360 with February month-end rules, 1–4 use actual/actual, actual/360, actual/365 and European 30/360. Calc actual/actual uses 366 within one leap year. |
| Calc `ORG.OPENOFFICE.WEEKS`, `ORG.OPENOFFICE.MONTHS`, `ORG.OPENOFFICE.YEARS` | Truncate start, end and mode. Mode 0 counts signed whole units and mode 1 counts Monday, month or year boundaries. Weeks uses bounded signed 32-bit arithmetic. |
| Calc `ORG.OPENOFFICE.DAYSINMONTH`, `ORG.OPENOFFICE.DAYSINYEAR`, `ORG.OPENOFFICE.WEEKSINYEAR`, `ORG.OPENOFFICE.ISLEAPYEAR` | Truncate a Gregorian serial and return month/year length, ISO week count or a 1/0 leap-year flag. |
| `NETWORKDAYS`, `WORKDAY` | `NETWORKDAYS` floors serials, counts inclusively and negates reversed intervals. `WORKDAY` truncates start, offset and holidays, then counts signed workdays from the next day. Zero keeps the start. Start and result must be Gregorian. |
| `EDATE`, `EOMONTH`, `YEAR`, `MONTH`, `DAY` | Month shifts truncate both operands and require Gregorian start and result. `EDATE` clips to the destination month and `EOMONTH` returns its last day. Component extraction floors serials in `DATE`'s result range and keeps negative dates without the fictitious 1900 leap day. |
| `WEEKDAY`, `WEEKNUM`, `ISOWEEKNUM` | `WEEKDAY` types are 1–3 and 11–17. Default 1 counts Sunday as 1, and empty or invalid types give `#VALUE!`. `WEEKNUM` modes are 1, 2, 11–17, 21 and 150. Default or empty uses 1. Invalid modes give `#VALUE!`. Conventional week 1 contains January 1 and counts can reach 54. `ISOWEEKNUM` uses the ISO rules of modes 21 and 150. |

Calc add-ins accept serials and unzoned ISO dates and timestamps. Other text
uses editor coercion. Date-difference modes accept logicals.

Business days default to Saturday/Sunday weekends and accept exactly seven Sunday-first
numeric or logical flags in a constant array or same-sheet row or column. Holiday
scalars, arrays and explicit ranges qualify.
Ranges skip blanks/text, though Calc can count numeric text in ODS `WORKDAY`.
`COM.MICROSOFT.NETWORKDAYS.INTL` and `COM.MICROSOFT.WORKDAY.INTL` take a live
weekend code or Monday-first mask. `WORKDAY.INTL` floors start, offset and holidays.
Alias holiday arrays accept numeric text, ISO date/timestamps and empty strings.
Locale-dependent date text requires permission. Complete Calc `NETWORKDAYS` and
the two INTL forms keep a single-cell array with an explicit multi-cell holiday
column or one fixed by an unshadowed workbook name. Applicable inputs are local cells.

ISO extraction keeps midnight precision and whole-hour rollover. Week functions
floor serials and truncate modes. Year ends, mode 150 and extreme serials can vary
by editor. Eligible calendar operands can share a scalar `IF` within formula limits.
Calc can import empty text as blank or reject nested `LET`.

### Criteria and lookup formulas

Whole-cell text criteria and lookup keys ignore case. Logicals can become
`TRUE`/`FALSE`. Editors can differ on numeric text, formatted values and Unicode
folds.

| ODF mode | Criteria and keys |
| --- | --- |
| Regex | Escaped punctuation is literal. Regex operators in criteria require loss permission. Regex lookups skip blanks and need Microsoft 365 and an authored pattern or choice. Unsupported ICU syntax and arbitrary editable patterns require permission. |
| Literal | Literal punctuation. |
| Wildcard | Editable `*`, `?`, `~*`, `~?` and `~~`. Active criteria need Microsoft 365 or equivalent `REGEXTEST`. |

Direct criteria ranges accept numeric and logical literals, numeric comparisons,
empty strings and whole-cell text equality or inequality. Names and validation
helpers need fixed sheets and axes. `SUMIF` and `AVERAGEIF` use the criteria
area when values are omitted. An explicit reference projects that shape from its
top-left and clips to the grid. Bounded literal `COUNTIF` over a direct local area
gives zero for no match and `#REF!` on deletion.

`COUNTIFS`, `SUMIFS`, `AVERAGEIFS`, `COM.MICROSOFT.MINIFS` and
`COM.MICROSOFT.MAXIFS` accept up to 127 equal-shaped pairs. Literal averages
and extrema and live Calc value reductions skip blanks/text and propagate selected
errors. Literal averages skip logicals, though Calc can count them. Extrema and
live Calc reductions count logicals as 1/0. With no eligible values, sums and extrema
give zero and averages give `#DIV/0!`.

Bare `N(cell)` matches numeric and logical keys. Ordered criteria join `"<"`,
`"<="`, `">"` or `">="` to `N(cell)`. Blank and text thresholds become zero.
Ordering uses Calc rendered precision and is approximate outside exact integers
below 2⁵³. Excel can flush subnormals. Standalone bare Calc `COUNTIF` accepts
a direct multi-cell area and foreign area or threshold, skips blank/text/error
keys and checks threshold errors first. Concatenated `"="&N(cell)` can also
match text using the editor decimal separator, with permission, in a direct local
area. It accepts exact integers below 2⁵³ in magnitude or binary representations
of hundredths below 10¹² in magnitude. Other inputs give `#N/A`.

These live profiles require loss permission. A direct area occupies one sheet.
Local references are unqualified. Aligned ranges have equal shape.

| Criterion | Eligible functions and operands |
| --- | --- |
| Bare or ordered with projected values | `SUMIF` and `AVERAGEIF` take a direct area with omitted values or a direct value anchor/range. A bare criterion area is local. Ordered areas and direct threshold cells can be foreign. |
| Ordered count | `COUNTIF` accepts direct columns, rows or rectangles of 2–1,048,576 positions, with possible foreign area or threshold. Threshold errors precede deleted-area `#REF!`. |
| One ordered | `SUMIFS`, `AVERAGEIFS`, `MINIFS` and `MAXIFS` over equal-height direct local columns. |
| Two ordered | All five multiple-criteria functions with aligned direct local multi-cell areas. Standalone value reductions also accept foreign areas and thresholds. `COUNTIFS` accepts foreign areas with at least one foreign threshold. |
| Three ordered, or one/two ordered plus a numeric literal | All five with aligned direct multi-cell areas and thresholds on any sheet. Literal in any position. |
| Ordered singletons | Two or three ordered thresholds with explicit identical relative endpoints on local one-cell ranges. Two ordered `COUNTIFS`, `MINIFS` and `MAXIFS` also accept these ranges on foreign sheets. |
| Two bare or bare plus ordered | All five standalone Calc functions with aligned direct local multi-cell areas and thresholds on any sheet. Mixed order also accepts foreign areas. Two bare thresholds permit foreign `COUNTIFS` criteria areas or a foreign `SUMIFS`/`AVERAGEIFS` value area with local criteria. |

**Partial-cell tests.** All five accept one blank or occupied test with one or
two ordered thresholds over bounded direct multi-cell areas. `""` and `"="` match physical blanks. `"<>"`, all-star
wildcards and `(?s).*` match occupied cells, including formula-empty text.

Single-cell matrices accept case-sensitive regex substrings such as `(?-i:cat)` over
`IF(ISTEXT(range);range;"")` with identical references and bounded direct areas.
`COUNTIF` takes this test alone, and all five also take it with up to two ordered
thresholds. Regex bodies have 1–32 ASCII letters, digits, spaces, hyphens or
underscores. Start anchors `^` and `\A` and absolute end `\z` qualify inside
or around the case-sensitive group. Terminal `$` keeps caches because Calc can
match before a final line break. Wildcard substrings between stars (e.g. `*20~**`)
need an ASCII digit and at most 32 decoded characters, with escaped wildcards,
spaces, hyphens or underscores. Other partial-cell tests keep caches.

Different anchors on projected one-cell ranges can resize on copy. One-cell
projections allow bare or explicit singleton companions. Multi-cell projections need
multi-cell companions. A bare blank/nontext projection gives Calc’s invalid-range
error or Excel’s `#VALUE!` unless a later threshold supplies an error. When a later
range is also deleted, Calc can report a reference error where Excel gives
`#VALUE!`. Formula-empty text counts as text. Unequal ranges recover when both
axes align.

**Quoted and parsed numeric criteria.** With one or two ordered thresholds,
quoted integers and percentages allow a sign, leading zeros and up to 15 ASCII
digits, with a trailing `%` for percentages. Numeric and logical keys compare
numerically. Text matches the authored spelling. Other quoted forms keep
caches. Literal `NUMBERVALUE` compares signed decimals with up to 15 ASCII
digits with distinct literal `.` and `,` separators. Grouped forms use a leading
group of one to three digits followed by groups of three. Localized grouping also
accepts space,
no-break or narrow no-break space, straight or curly apostrophe, and Arabic
thousands punctuation. The Arabic decimal pairs with the Arabic thousands
separator. With permission, these literals can stay live over bounded direct
areas in standalone `COUNTIF`, `SUMIF` and `AVERAGEIF`. A deleted value anchor can remain
shifted in Calc until re-opened as `Err:504`. Excel gives `#REF!`.

Live Calc `NUMBERVALUE(T(cell))` requires loss permission. Comma decimal accepts
period, ordinary space, no-break space or narrow no-break space grouping. Dot
decimal accepts comma, ordinary space or straight/curly apostrophe grouping. The
Arabic decimal and thousands separators also pair with ASCII digits.
`COUNTIFS` accepts this parsed key in any position with one to three ordered
thresholds. The four value reductions accept it with one or two ordered thresholds
and a separate value range. Ranges can be foreign, must start aligned and bounded,
and only numeric and logical keys match. Value reductions, three-threshold counts,
qualified linear counts and shorter qualified counts use a save-aware length bound
below 8,192 characters to reserve room for sheet renames. The latter include
comma decimal with period, ordinary space or no-break space, dot decimal with
ordinary space or apostrophe, and the Arabic separator pair. See
[text conversion](#text-conversion) for numeric precision limits.

Live value reductions take the first selected error in column order. Sums and
averages limit accumulated rounding. Excel gives `#VALUE!` for unequal ranges
or above 1,048,576 positions. Calc can give `Err:502` for unequal ranges. Threshold
errors precede missing ranges in reverse order for sums, averages and extrema.
With three ordered criteria, unequal shapes in the final two ranges precede the
first threshold error. Parsed criteria check the last threshold first. Deletions
can reopen as Calc `Err:504` or `Err:517` versus Excel `#REF!`. Partial row deletion
can resize differently. Qualified initially unequal areas with numeric or quoted
literals and one or two ordered thresholds recover when aligned.

With permission, whole-cell wildcard `COUNTIF`/`SUMIF` take a live local criterion
and bounded aligned local areas. Deletion gives `#REF!`. Other dynamic criteria,
unqualified tildes, ordered text, 3-D ranges and locale-dependent coercion require
permission.

**Database functions.** `DSUM`, `DCOUNT`, `DCOUNTA`, `DAVERAGE`,
`DMIN`, `DMAX`, `DPRODUCT`, `DGET`, `DVAR`, `DVARP`, `DSTDEV`
and `DSTDEVP` accept live database and criteria rectangles in literal or
wildcard mode, selected by field index or header. Up to 16,384 conditions
AND within rows and OR across populated rows, including insertions.
Headers or empty conditions alone match all. Regex requires permission.

Fixed workbook and local names, aliases, database names and qualified
`OFFSET`, `IF`, `CHOOSE` and `INDEX` can select ranges. `INDEX` takes scalar positions within one sheet. Named selectors can read very hidden sheets.
Caller-relative selectors can use qualified normal/lognormal distributions,
`EXPONDIST`, `WEIBULL`, `PHI`, `GAUSS`, `ERF`, `ERFC`, `STANDARDIZE`,
`MOD`, `POWER`/`^`, `SQRT`, `LN`, `LOG10`, `LOG`, `ASIN`, `ACOS`
and `EXP`. Scalar `IF` accepts numeric comparisons and case-sensitive
cell equality/inequality. Logic and `IFNA` can compose qualified predicates.
Out-of-grid positions give reference errors.

| Function | Sample and results |
| --- | --- |
| Numeric reductions | Numbers, logicals as 1/0 and selected errors. An empty numeric sample gives `#DIV/0!` for averages, variances and deviations, and zero for sums, products and extrema. Sample variance/deviation need two values. |
| `DCOUNT`, `DCOUNTA` | Omitted, rounded-zero index or identical database rectangle counts matches. Other multi-cell named fields give an argument error. `DCOUNTA` counts formula-empty text. |
| `DGET` | One selected field, including text, logicals and errors, also in names. No match or selected physical blank gives `#VALUE!`. Multiple matches give `#NUM!`. |

Recalculation needs modern arrays. Calc can lose empty text or embedded LF on
import, changing matches.

**Lookups.** Bounded areas accept absolute names, qualified local names and
local shadowing. Numbers and logicals share a match class. Exact text keys can
use literals, references and simple number/Boolean strings.

| Lookup | Operands and behavior |
| --- | --- |
| Exact `MATCH`, `VLOOKUP`, `HLOOKUP` | Use `0`, `FALSE()` or empty final slot. Edited `MATCH` needs a row, column or cell. Literal/wildcard modes accept scalar keys and fixed singleton names. Text searches nonblank entered text, including numbers/errors. |
| Legacy sorted | Numeric ranges accept numeric/logical keys, scalar modes and singleton names, including numeric or Boolean text in qualified expressions. `MATCH` truncates mode, with 1/default ascending and −1 descending. `VLOOKUP`/`HLOOKUP` use ascending for true, nonzero numeric literals or default. Result indexes floor scalar values. Multi-cell indexes require permission. |
| `LOOKUP` | Ascending first column of square/tall tables or first row of wide tables, with numeric/logical key. Omitted values return the opposite edge. Empty third argument gives zero. Explicit vectors can extend within the sheet and named vectors follow edits. Direct text in `SUM` gives `#VALUE!`. |
| `COM.MICROSOFT.XMATCH`, `COM.MICROSOFT.XLOOKUP` | Scalar keys, bounded vectors and fixed singleton key/fallback names. Exact, nearest, wildcard and regex in either direction, plus sorted binary exact/nearest. Blank key searches empty text, omitted XLOOKUP key searches blanks. Error key cells use zero to choose the key error or fallback. |
| Live first/last exact | With permission, complete Calc `XMATCH` and `XLOOKUP` accept `IF(local cell,1,-1)` or its reverse, direct local key/fallback and aligned local vectors. Mode errors precede reference/key errors. Excel gives `#REF!` for deletions and `#VALUE!` for invalid direction or unequal ranges. Calc can give `Err:509` after removal and `Err:504` after reopen. |
| `XLOOKUP` arrays | Authored results match the search axis, with vertical for a singleton. Multi-value results convert logicals to numbers. Numeric reduction keys can run repeatedly. |

Nearest linear matching uses the key class and can select a later physical blank.
Binary search skips blanks and uses editor collation. Calc can miss keys or
exceed bounds in horizontal binary search. Unmapped computed keys use native
matching. `VLOOKUP`/`HLOOKUP` return logicals as numbers. Selected blanks can
appear as empty text while type checks and arithmetic still distinguish the two.
Calc-locale sorted legacy text, whole axes, 3-D areas, named lookup definitions
and single-cell or cross-sheet-edge `LOOKUP` extensions require permission.

**Text positions.** `LEN`, `LEFT`, `RIGHT`, `MID`, `REPLACE`, `FIND` and
`SEARCH` request Excel Compatibility Version 2 to count supplementary characters
once. Older Excel can count them twice.

| Function | Live profiles and limits |
| --- | --- |
| `SEARCH` | Literal mode escapes editable wildcards, wildcard mode uses criteria tokens, and regex accepts literals or complete `\Q…\E` quotations. Other regex requires permission. Direct literal/wildcard calls check start, subject, then needle. Start accepts logical text. |
| Direct-cell `SEARCH` | Explicit UTF-16 starts return character positions after Calc resave. An intact supplementary pair is one wildcard character, with one matchable unit at an interior start. Excel requires modern arrays and `REGEXTEST`, `REGEXREPLACE` and `REGEXEXTRACT` for supplementary wildcards. Whole-cell `IFERROR` and `ISNUMBER` can wrap the complete call with a live cell or nonempty literal needle. `IFERROR` needs a numeric literal fallback. Excel can miss multi-character folds. Calc can differ around imported LF. |
| `FIND` | One-based case-sensitive, including pointwise authored arrays. Empty needle gives `#VALUE!`, logical text becomes 1/0. Scalar UTF-16 starts return character positions. Literal starts truncate into 1–32,767. Omission or a literal truncating to one keeps supplementary positions after compatibility flag loss. Whole-cell `IFERROR` needs two direct cells, omitted or direct-cell start, and a numeric literal fallback. |

Native `SEARCH` handles empty or BMP-only subjects, patterns beyond 4,679 Excel
`LEN` units and generated calls exceeding formula size or nesting limits. Composed
wrappers must also fit those limits.

### Defined names and saved results

| Feature | Mapping and limits |
| --- | --- |
| Syntax | Workbook and sheet names are case-insensitive, up to 255 letters, digits and underscores. Reserved names, native addresses and same-scope duplicates fail. Unprefixed OpenFormula expressions can start with `=`. Declared Calc names that resemble out-of-grid addresses can still resolve. |
| Relative references | Rebase from an existing sheet and cell. Fixed qualifiers remain fixed and omitted qualifiers follow the caller. Reference `INDEX` accepts cells, rectangles and whole axes. Guarded `INDEX` and `OFFSET` give `#REF!` outside the grid. Relative sheet displacements and 3-D areas are unsupported. |
| Scope | In Calc worksheet formulas, a local alias to an earlier local name for a fixed foreign rectangle outranks a same-named workbook target. `OFFSET` accepts local/workbook names and forward references. Generated hidden sheets preserve qualified shadowed workbook names and sheet counts/indices. Ambiguous workbook fallback from a qualified sheet or dependence on omitted anchors requires permission to drop affected definitions. |
| Saved results | Preserve numbers, Booleans, strings and empty/missing states. Rich text requires permission. Formulas request full auto recalculation. Calc manual `AutoCalculate` clears load, full and save requests. Forced formulas set the cell calculate flag. |
| Saved errors | `calcext:value-type="error"` reads nonempty `office:string-value` or the paragraph. With loss permission, map `Err:502`, `Err:504`, `Err:508`–`Err:511` and `Err:522` to `#VALUE!`, `Err:518` to `#N/A`, and `#ADDIN?` or `#MACRO?` to `#NAME?`, with diagnostics. Unknown tokens fail. |

## Links, pictures and notes

### Hyperlinks

Whole-cell links keep URI, cell, range and name targets, titles, labels, supported
formatting and numeric/formula values. Relative URIs rebase to the outer document without opening
targets. Valid unnested anchors can omit the simple-link type. Repeats share ranges
within 65,530 records per sheet. Lossy conversion uses the first usable target for
partial or differing anchors and keeps labels for unmapped package-member links,
self-queries, XML base overrides and other unmapped targets.

### Pictures

| Aspect | Support and limits |
| --- | --- |
| Bindings | PNG, JPEG and SVG manifest members, including unreferenced ones. First supported alternative wins. SVG in Office 2019+ retains the first later PNG/JPEG fallback. Older editors can omit SVG-only frames. Missing members, malformed containers and unsafe SVG roots fail without decoding pixels or resolving resources. |
| Placement | Absolute sheet, one-cell or two-cell anchors. Endpoints override dimensions. Repeats shift relative axes and get unique IDs. Stack ties follow source order. Names, alt text and inherited flips survive. Missing geometry uses raster size/aspect ratio or omits SVG-only frames with permission. |
| Opacity and crops | Inherited alpha supports resets and 0–100% in 0.001% steps. PNG/JPEG with physical density and no EXIF keeps signed crop insets to 0.001% of source size. `fo:clip="auto"` resets crops. Empty crops fail. SVG, EXIF or missing density need permission to drop a crop. |
| Transforms | Fixed absolute LTR pictures keep ordered translations and rotations. Other anchors, grouping, scaling and shear need permission. |
| Color | Standard mode, 100% gamma and neutral adjustments by default. Editable brightness/contrast needs a fixed opaque ungrouped sheet watermark, opaque 8-bit RGB PNG and a parentless direct automatic style without conflicting effects, ancillary chunks, interlace, crops or transforms. Other effects, external images, unsupported objects and links need permission. |

### Shapes and groups

Positive-extents groups keep hierarchy, order, geometry and metadata with sheet,
fixed-cell or resizing-cell anchors. Empty/collapsed groups, effects and separate child anchors need
permission.

With permission, `drawooo:display="none"` keeps editable hidden fixed top-level groups, direct
rectangular members and fixed ungrouped rectangles. Showing a group leaves individually
hidden members hidden. Calc can lose nonprinting on ungrouped rectangles after
visibility edits. Screen-only and printer-only shapes need permission.

**Geometry and paint**

| Profile | Support and limits |
| --- | --- |
| Rectangles, circles, ellipses, lines | Plain/circular corners, editable center/radius or bounds rounded to EMUs, zero size and negative positions. Picture anchors/repeats apply. Solid or absent RGB paint with opacity and width. Unqualified default paint and elliptical corners need permission. Excel keeps corner guides, which Calc can render differently. |
| Fixed unlabeled Calc shapes | Sheet-anchored diamonds, right triangles and upright centered isosceles triangles keep contours, text areas and connection sites. Right triangles allow both flips. Calc can lose vertical flips above or left of the sheet. Custom contours, adjustments, labels, connector attachments and other mirroring are unsupported in this profile. |
| Rotation | LTR fixed unlabeled rectangles or full noncircular ellipses keep rotation then translation. Up to 45° counterclockwise or below 45° clockwise. Other angles/skew need permission. Calc can lose rotated shapes moved above the sheet on resave. |
| Gradients | With permission, fixed plain rectangles and full fixed unlabeled ellipses keep two-color linear gradients when drawing and insertion paint match. A whole-percent rectangle fill border below 100% sets the first stop. Warnings cover lost independent borders, named palettes and reusable insertion paint. |
| Open arcs, chords, sectors | Degrees, grads or radians, zero sweep for equal angles. Missing angles omit shape and label with permission. Collapsed bounds or distinct ends collapsing at 1/60000° fail with `UnsupportedInput`. Guides survive unequal resizing. |
| Polygons, polylines, paths | Editable view-box scaling, absolute/relative moves, lines, cubics, quadratics, reflection and closure. Unrepresentable precision fails. Absolute standalone untransformed paths allow one or two axis-aligned elliptical arcs with positive radii between cardinal points. Use one contour, a tight view box and explicit no fill if open. Moving/resizing preserves sweeps and following lines. Calc keeps qualified two-arc tail-point and radius edits. |
| Regular polygons and stars | Corner count, concavity and signed sharpness on a 2^30-unit axis grid. Inherited round/bevel/miter joins and butt/round/square caps. Miter limit 4 and viewport dimensions up to 2,147,483,647. Degeneracy, deprecated or unspecified joins and omitted zero-view-box paths need permission. |

Other elliptical arcs, mixed open/closed filled paths, empty paths and path groups
are unsupported.

**Labels and text boxes**

Labels keep styling, script fonts, spaces, tabs, breaks, alignment and insets. Boxes share
shape anchors, paint and shadows, with fixed dimensions or cell endpoints. With
permission, opaque fixed ungrouped rectangles keep fill-dependent text color.
Explicit RGB stays fixed. Calc can fix automatic color on resave.

| Setting | Editable profile | Requires loss permission |
| --- | --- | --- |
| Wrapping | Inherited/reset `fo:wrap-option` even on empty shapes. Graphic/paragraph `style:punctuation-wrap` includes empty insertion. Calc can drop wrapping on save. | Punctuation wrapping in cells, notes and print stories. |
| Flow | Horizontal LTR/RTL, Asian vertical (`tb-rl`/`tb`, `tb-lr`) and sideways. Start/end follow paragraph direction. `page` follows shape/anchor. Uniform vertical paragraphs orient the body. Calc can misrender Mongolian or lose horizontal column direction. | Mixed and editing-time automatic directions. Unsupported flow elsewhere is diagnosed. |
| Tabs | Up to 32 inherited/reset left, center or right stops. Positive physical intervals on direct Calc automatic paragraphs in fixed sheet-anchored boxes, including explicit intervals on two paragraphs. Editors can differ after the last stop. | Character alignment, leaders and other intervals. |
| Language | Latin, East Asian and complex languages with inheritance and span overrides. Empty insertion keeps one. | Conflicting insertion languages or languages in cells, notes and print stories. |
| Spacing and kerning | Automatic height uses font metrics. Horizontal LTR boxes keep direct fixed spacing to 0.01 pt, whole percentages and normal resets. Excel applies explicit kerning/resets. Calc can ignore them on import. | Minimum, additive and font-independent spacing. |
| Letter spacing | Physical spacing and `normal` on direct spans/plain paragraphs with exclusive automatic label styles in dimensioned ungrouped sheet anchors. | Other tracking, drawing/insertion styles and automatic inter-script spacing. |
| Paragraph geometry | Fixed ungrouped horizontal LTR boxes with exclusive direct automatic styles keep physical left margins separate from insets, first-line/hanging indents starting inside the body with positive left margins and 0.01 pt before/after spacing. Calc uses the larger adjoining margin. | Positive right margins and first-line indents at zero left margin can disappear on resave. |
| Box height | With permission, a fixed-width ungrouped sheet-anchored box with one wrapping LTR paragraph and no size bounds keeps automatic height and can shrink below the saved minimum. Other growth keeps saved size. Calc can lose box flags and empty insertion defaults. | Linked boxes, nested lists or tables, and size constraints. |
| Decorative boxes | Fixed ordinary boxes with an exclusive automatic graphic style. False retains titles/descriptions. Marking decorative in Excel clears alternatives. | True with alternatives. |

Solid single/double underlines keep fixed paint and local text-color resets.
Bold single qualifies on exclusive direct automatic spans with color selectors in
ungrouped boxes, matching graphic/insertion automatic styles in fixed ordinary
boxes (including paragraph overrides), or named graphic styles with fixed RGB or
text-following paint and one exclusive automatic child on fixed plain labels.
Untyped color selectors give one line in direct automatic spans/paragraphs and
child graphic styles. Other inherited double-line overrides can need permission.
Other automatic text color becomes fixed with a warning. Links and unsupported
layout/paint need permission.

**Connectors and shadows**

- **Routes.** Straight, 2–5 orthogonal segments or 1–4 open cubics matching a preset
  within 0.01 mm at bends and 0.02 mm per control axis. Ordinary same-sheet rectangle
  attachments use matching side midpoints. Unresolved attachments keep the saved
  route. With permission, other open cubics become editable freeforms without routing or attachments.
  Other routes are omitted with warnings. Excel can recompute bends. Calc can drop links or drawings.
- **Shadows.** Shapes, pictures and notes inherit visibility, RGB, opacity and signed
  physical offsets. Visible shadows need color and both offsets. Hidden shadows
  omit inactive parameters. Native shadow units are EMUs and 1/60000°.
  Resizing keeps the physical offset. Blur is unsupported.

### Charts

Inline and manifest charts keep cross-sheet names and values linked. Hidden cells
plot by default. Errors stay in cells.

Local tables use text labels, General numbers and dotted ranges (`local-table.A2:.A4`).
Row tables put categories on top, names at left. Editors choose orientation. Percent stacks in
bars, columns, areas and lines need nonnegative data, automatic bounds, 20% ticks
and a separate `0%` axis. Bars, columns and lines allow en-US.

`draw:stroke="none"` removes the chart-space outline. Local bars, columns and
automatic unmarked lines keep outline-free solid RGB walls, including qualified
manual column clusters. Empty style sections qualify. Application properties keep
embedded chart generators. Other walls, floor paint, local formulas/formatting,
escape-like text, external workbooks, replacement images, 3-D and unlisted
content need permission.

#### Plot types and series

Rectangular category levels on bars/columns and column-line combinations need
equal counts in one value direction.

| Plot | Data and edit limits |
| --- | --- |
| Bars and columns | Equal category/value counts, automatic orientation, percent-stack precedence, blank gaps and series paint on negatives. Local gaps 0–500% (default 100%), overlap −100% to 100%. Local automatic plots include rows, horizontal bars and stacks. Sparse column clusters need explicit gaps, stacks explicit zero. Linked automatic clusters with default spacing overlap one series per scale, primary first, on shared text or [date categories](#axes-and-layout). Side-by-side series and other dual axes need permission. |
| Areas | Solid paint, categories at ticks, overlaps or (percent) stacks. Blanks and local all-zero categories default to zero. Overlaps allow gaps. Local row stacks need `chart:treat-empty-cells="use-zero"`. Rotation, stack gaps and spans need permission. |
| Lines and XY scatter | Unequal lengths and unstacked gaps, spans or zero. Lines allow numbered categories and default to gaps. Scatter defaults to spans, numeric axes and reusable X. Two linked series on separate scales can share X or use separate X ranges. Automatic layout hides X. Visible forward linear X accepts automatic/fixed bounds and majors. Forward log X needs base 10, fixed positive bounds and automatic spacing. |
| Linked lines | Automatic unstacked lines allow two value axes, primary first. See [shared categories and cubic splines](#axes-and-layout). Linked stacks need `chart:treat-empty-cells="use-zero"`. Loss mode uses zero for other stack policies and horizontal categories for rotated plots. |
| Local lines and scatter | Unlinked axes use General or default/en-US formats with one required integer digit (also en-GB on lines). en-US/de-DE grouping needs a fractional digit and applies only to unstacked lines or scatter. Scatter uses automatic scales with fixed decimals or percent. On lines, optional-only decimals and French/German percent with required fractional digits need permission for separators. |
| Local series and markers | Scatter keeps names, implicit headings and independent row/column X/Y literals with a complete pair. Blank policies retain missing coordinates and markers. Lines use opaque strokes. Unmarked stacks use explicit zero for blank/all-zero categories. Markers need permission on opaque/marker-only scatter and solid/qualified dashed lines. |
| Columns with lines | Clusters or stacks then ordinary lines keep ranges, paint and markers. With [linked dates](#axes-and-layout), automatic clusters and straight lines share a scale or split one primary column and one secondary line with its own scale, ticks, title and format. Loss mode omits hierarchical stacks, horizontal/percent-stacked plots and interleaving. |
| Local columns with lines | Automatic clusters then lines keep data, scales and formats. Solid/qualified dashed lines allow matching-fill square/diamond markers, editor outlines and one series-painted point shape/size override per line. Explicit gaps keep blank points/series. With permission, one rectangular dash keeps width-relative lengths/gaps and loses shared edits. |
| Radar | Equal category/value counts, solid paint, marker/point overrides, independent directions and gaps, zero or spans. Stacks and axis titles need permission. Local plots need complete column categories. Automatic unmarked/filled plots keep qualified opaque paint. Automatic lines/marker-only plots keep equal square/diamond markers. Solid lines inherit initial marker paint and edit independently. Series recoloring updates both in Calc, while Excel can leave markers unchanged. |
| 2-D bubbles | Equal X/Y/size lengths, reusable first domains and solid paint. Points need X/Y and positive size. Local automatic columns use independent ranges with at least one number each and size-column titles. Blanks and nonpositive sizes stay editable. One of two Y ranges can be wholly blank with complete X/size and a point in the other series. Excel keeps blanks on reopen. Title-only labels sit above or centered. Other fields, captions, positions, paint, categories and blank policies need permission. |
| Pies and doughnuts | Optional categories/gaps and one value range per pie/ring, including `chart:circle` in `chart:ring`. Automatic holes accept 10–90%, default one band rounded to whole percent. Smaller defaults need permission. Clockwise slices and ring direction choose the outside series. Degree/gradian/radian angles round to degrees, clockwise at ties. Counterclockwise or fractional degrees need permission. Local pies/doughnuts require one clockwise series. Automatic legend-free doughnuts also allow two clockwise column rings with an explicit reversed category axis and the first series outside. Other local directions or series counts omit the plot with permission. |
| Worksheet OHLC | Automatic four-series plots without a legend keep text/linked dates, labels and opaque rise/fall/high-low paint. Volume overlays need one left column and a fixed linear right price scale. Calc can switch to category axes after rebinding. High-low-close, local data, other overlays, automatic overlay prices and legends need permission. |

Two marked, connected local radar series allow independent or wholly blank values,
a value axis and explicit gaps with at least four categories. Zero needs an
automatic or fixed zero-to-positive scale. Calc can reverse spokes on save with
permission. Excel can save `#N/A` after local radar or bubble array reassignment.

**Area and line combinations**

Combinations keep live names, values and independent straight lines. Local plots
need a number and plot typed blanks at zero, including endpoints, series and
categories. Linked combinations need explicit zero.

| Area profile | Scale |
| --- | --- |
| Linked text, one overlapping area | Automatic, qualified fixed linear or separate right line axis. |
| Linked categories, two or three stacked areas | Automatic linear bounds and ticks. |
| Local columns, one overlapping area | Automatic. |
| Local columns, two or three stacked areas and a line | Automatic or rising fixed nonnegative bounds. Automatic or explicit majors. Positive floors allow zero, in-range value crossings and interior whole-category crossings. |
| Standalone local column stack | Two or three nonnegative series with at least one number. Automatic scale or rising fixed nonnegative bounds, visible labels, zero crossings and automatic or positive explicit majors. See [minor spacing](#axes-and-layout). |
| One linked area and one or two lines spanning zero | Visible labels, zero crossings and a positive major. Right and wide-bottom legends keep qualified paint. |

| Independent linked axes | Bounds, crossings and edit limits |
| --- | --- |
| Positive floors | Labeled fixed scales keep crossings. Either major can be automatic when neither axis has a divisor. Eligible scales keep [initial minor spacing](#axes-and-layout) with permission. With permission, a fixed left major/divisor two can accompany an automatic right major/divisor five. Both axes need rising fixed linear bounds with positive floors, forward visible axes and labels, and outward minor ticks. The visible forward category axis also needs explicitly visible labels. Category and primary value crossings are zero, the secondary crosses at maximum and has no minor grid. The right uses automatic minor spacing and reports the omitted divisor. |
| Two fixed scales spanning zero | Explicit value labels, majors and category label setting, with no minor divisors. Each zero follows its scale. Hidden labels on a visible forward category axis can show at primary zero with default placement. |
| One fixed scale spanning zero | Companion automatic (follows its series) or fixed with a nonnegative floor. Fixed axes need explicit majors, zero/right-end crossings and no divisors. Both value axes and the visible forward category axis need explicit label settings. Calc clips fixed scales independently. |

Loss mode omits plots with unsupported legends, axes or annotations. Replacing
Calc's data table can duplicate an overlapping line as an area.

**Paint, markers and interpolation**

| Feature | Support and limits |
| --- | --- |
| Cartesian paint | Solid/absent RGB strokes with width and opacity, plus solid/absent bar/column RGB fill with opacity. Complex paint needs permission. Local dashes take one segment or two groups of one or two, with whole-percent lengths/gaps. Rectangular presets default to flat caps. Square caps qualify, and round caps need gaps over 198% of width. Shared presets become independent. |
| Markers | Hidden by default on lines/scatter. Named/automatic plot, series and point symbols, with point hiding or recoloring. Independent markers inherit line color and use 2–72 whole points. Local square, diamond, circle, cross, plus, up-arrow and horizontal bar markers need equal sides in whole points or equivalent Calc hundredths of a millimeter. In-range repeated square/diamond/circle overrides keep index, glyph, size and inherited paint. Paint can lag or stay fixed after edits. Unequal size, rounding, other glyphs and images need permission. |
| Interpolation | Series `chart:lines` overrides scatter flags and stroke visibility. Default lines and unit-resolution splines use straight segments. With permission, other splines use native smoothing and steps become straight. Series-local interpolation and line visibility flags also need permission. |
| Circular paint | Series/points keep solid RGB, opacity, absolute outline width and no fill or stroke. Points inherit omitted paint. Repeats keep indices. Automatic slices use theme colors. Whole offsets 0–100% include zero overrides. Larger offsets or out-of-series point styles need permission. Calc can show multi-ring offsets on the outer ring. |

#### Axes and layout

| Setting | Support and limits |
| --- | --- |
| Scale and crossing | Cartesian directions and start/end/numeric crossings, subject to editor clipping. Linear and base-10 log axes keep independent finite endpoints, including fractional percentages. Omitted bounds are automatic. Nonfinite/unordered bounds, nonpositive log bounds and numeric category scales need permission. |
| Format | Local number, currency or percent formats or worksheet-linked formats. Linked percent scales use the plot. |
| Labels | Near-axis or outside either perpendicular endpoint, with reversal. Hidden by default on bars/columns. Hidden orientation and stacked direction survive. Whole turns normalize. ±90° round to 1/60000°. With permission, `near-axis-other-side` uses the usual side and hidden labels lose alternate positions. Larger angles or nonzero stacked angles need permission. |
| Grids and ticks | Major/minor grids keep solid RGB, width, opacity and no stroke. Ticks face in or out, cross or are absent. Scatter keeps both major grids. With permission, dashed grids become solid, detached ticks move to the axis and supported fixed category/log intervals use automatic spacing. Eligible fixed-major linear axes use an initial equivalent minor interval. Eligible automatic majors can omit a divisor and use automatic minor spacing. |
| Layout | Complete in-viewport manual rectangle or automatic layout. Automatic layout ignores cached geometry and needs permission for partial/out-of-viewport rectangles. Inner `chart:coordinate-region` overrides outer `chart:plot-area`. Drawing anchors survive. |

These minor-spacing profiles require loss permission.

| Authored spacing | Mapping |
| --- | --- |
| Fixed major and divisor | Initial fixed minor interval. Local column area stacks with two or three areas, with or without a line, need a positive floor and zero crossings. Linked areas need one line and a positive floor or two lines with bounds spanning zero. Both linked forms need outward minor ticks and a visible minor grid. Excel keeps the interval after major edits. Calc can recalculate it. |
| Automatic major and divisor five | One linked area with a straight line, or two or three local column areas in a stack with or without a straight line. The shared scale needs rising fixed bounds with a positive floor, visible labels, zero crossings, outward minor ticks and a visible minor grid. Warns and omits the divisor. Calc and Excel use automatic fifths through qualified bound edits and reopening. |
| Other standalone local column area stacks with automatic majors and an authored divisor | Omits the chart. |

After series array edits in a standalone local area stack, Excel can save `#N/A`
for the remaining blanks. Reopening preserves their positions and zero plotting.

Dual-scale linked lines and date plots need equal-length categories and a hidden
mirror. Separate visible category axes on linked lines need permission.
Automatic clusters and automatic unstacked straight lines without trends use
one worksheet date category range matching each series in length. Date formats
are worksheet-linked. Dual-scale clusters can also keep a fixed date format, with
one series per axis, default spacing, overlapping axis groups and a hidden category
mirror. Calc can detach links on save while keeping ranges and formats.

Single-scale lines and clusters use automatic spacing or positive whole days,
months or years in matching units. Qualified single-scale lines and dual-scale
clusters can fix either bound to a whole default-calendar date from 1900-03-01 through
9999-12-31 (serials 61–2,958,465). Other bounds, units, formats and incompatible
fixed-to-linked changes need permission. In loss mode, unqualified single-scale dates
use text categories and unqualified dual-scale date lines or clusters are omitted.

With permission, single-scale cubic lines keep dates, automatic bounds/minors and
approximate smoothing. Majors use whole years or matching explicit day/month base
and major units. Calc can clip crowded dates.

#### Legends

Plain legends have four docks. Painted profiles use right or bottom with opaque
RGB fill and outline. Outline widths range from half an EMU before rounding to
22 inches. `none` disables paint. Layout is automatic unless specified.

| Data and plot | Additional painted legend options and limits |
| --- | --- |
| Linked unstacked line | Fill, outline or both. Qualified manual layout. |
| Linked clustered columns | Qualified manual layout. |
| Linked scatter, bubble, areas and horizontal bars (including stacks and percent stacks) | Default painted profile. |
| Linked stacked and percent-stacked lines | Explicit zero. |
| Linked filled, unmarked or marker-only radar | Gaps and no point overrides. |
| Local clustered columns, unstacked/row-stacked areas, single-series clockwise pie/doughnut or clustered columns with unmarked lines | Default painted profile. |

Standalone local column area stacks and automatic area/line combinations use
right or wide bottom. Right reverses stacked bands, and wide bottom follows
series order. Linked stacks need explicit wide expansion. Standalone local stacks
reserve plot space. Conflicting expansion needs permission.

Linked overlaps on shared automatic axes accept plain legends. One linked area
with one straight line accepts painted right or wide bottom on a shared automatic
scale or a labeled fixed linear scale with rising nonnegative bounds and zero
crossings. Blank line values plot at zero, even below the floor. See
[minor spacing](#axes-and-layout).

Linked stacks, independent linked overlaps and local combinations/stacks allow
one point size across scripts, no paint or solid fill at 1–100% whole-percent
opacity, and an opaque solid outline.

#### Labels, trendlines and error bars

| Feature | Support and limits |
| --- | --- |
| Data labels | Native placement for linked values, categories, series names, legend keys and circular percentages. Series/points override visibility and plain separators. Value- or percentage-only labels keep compatible local, linked or point formats. Both together use defaults with permission. Plain captions replace automatic labels. Repeated/series captions become editable point text for the current range. Paired relative Calc offsets of −1 to 1 survive. Absolute positions, rich formatting and dynamic fields need permission. |
| Chart and Cartesian axis titles | One plain paragraph or cell link. Calc can show only saved text. With permission, styling and manual placement are dropped and multiple linked cells omit the title. |
| Trendlines | Scatter and unstacked lines, bars and columns support editable linear, polynomial (degree 2–6), logarithmic, exponential, power and applicable preceding-window moving averages. Periods 2–255 must be shorter than the series. Solid strokes, applicable forced intercepts, automatic equations/R² and nonnegative scatter forecasts survive. Other averaging placements, custom/styled equations and legacy regression need permission. |
| Error bars | Scatter X/Y and values on unstacked lines, bars and columns. Matching worksheet vectors supply directions. Fixed/percentage bars each share one finite nonnegative magnitude. Solid strokes and end caps stay editable. Standard deviation/error use editor statistics with permission. Asymmetric fixed bars, variance, maximum-value margins and plot/series error settings also need permission. |

### Notes

Notes retain authors, Unicode rich text, repeated attachments, geometry, visibility, alignment
and shadows. Authors are limited to 65,535 Unicode characters. Loss permission covers dates,
initials, ranges, lists, links, unmapped effects/geometry and keeping only the first note per cell.

- **Stroke and shadow.** Solid black outlines need positive width. With permission, solid
  round/miter strokes retain editable opaque RGB, direct or inherited from `Note`. Inherited RGB
  becomes local. Other colors use the Excel default. Opacity warns separately. Outline resets
  preserve visibility and shadows. VML uses Cartesian points. Excel rounds shadow opacity to
  16 bits. Calc can ignore shadows.
- **Joins and dashes.** With permission, unmirrored solid strokes on existing Calc notes keep
  local round/bevel/miter or inherited bevel/miter. They need positive local width, explicit
  100% opacity, flat/default caps, a local start-marker reset, and no end marker, visible shadow
  or corner radius. Bevel and inherited joins need black. Inherited 8:3 dashes need positive
  black stroke and a local start-marker reset. Inherited settings become local.
  Calc reopens Excel's `longDash` as solid.
- **Markers.** Exclusive existing-note styles with solid black stroke keep uncentered blocks
  and centered diamonds. At stroke widths 0/0.35/0.80 mm, block sizes are 2.10/2.10/2.40 mm.
  Diamonds are 3.50 mm at 0 and 4.00 mm at 0.80 mm. Shared/default declarations, disabled
  markers and other shapes or widths need permission. Excel reopens edited lines.
  PDF print can omit markers.
- **Fill and layout.** Solid RGB supports 0/25/50/75/100% opacity. Bound styles can inherit the
  graphic default RGB. Unbound notes use the Excel default, as do disabled fills and other
  opacities with permission. Text supports top/center/bottom and one paragraph alignment,
  including justification. With permission, mixed horizontal alignment takes the first,
  vertical justification uses the native setting, positive bound padding uses default insets,
  and fixed height or automatic width keeps saved dimensions. Editing can grow the note.

With permission, a plain continuation keeps the named `Note` Western face and size above 10 pt
after an explicit ASCII Liberation Sans 10 pt prefix in the same paragraph. Precomposed Latin-1,
Latin Extended-A and one soft break in a plain run qualify. Automatic prefix color preserves
inherited opaque RGB, and explicit regular resets preserve inherited bold/italic. Two spans
surrounded by plain text can appear in either order. One sets opaque RGB and resets weight,
the other resets italic. Other properties stay inherited. XLSX stores this in runs.
New notes use destination defaults.

## Validation and filters

### Validation

Whole-number, decimal, DATE, TIME and text-length rules support six comparisons
and inclusive `between`/`notBetween`, including blank, repeated and covered
cells. Plain prompts, dropdowns and stop, warning and information alerts survive.
Defaults allow blanks and hide prompts and alerts. Invalid values and caches can survive.

| Rule | Supported inputs and limits |
| --- | --- |
| Literal bounds | XML decimals. DATE starts at serial 61 in 1900 or 0 in qualified 1904 comparisons. Calc can read bare zero as an omitted interval bound. |
| Live bounds | One cell, supported name or scalar expression. DATE expressions and rolling times require the default epoch. Local DATE references rebase in either bound order. Excel can store edited January and February 1900 dates as numbers. Errors and name edits vary by editor. Multi-cell, standalone text and array bounds require loss permission. |
| Custom | Scalar `is-true-formula` accepts nonzero numbers and rejects zero and errors. Text coercion varies. Blank and blank-only rules can disable `allowBlank`. Calc can reject allowed blanks and some caller-sheet names. |

**DATE and TIME bounds**

Default-calendar DATE intervals with two absolute sheet-qualified cells keep
blank policy through copies and reopen under automatic A1 if every mapped DATE
interval uses fixed sheet-qualified cells or literals. All six 1904 comparisons
accept absolute sheet-qualified cells. Calc tracks qualified same-sheet relative
and mixed singleton bounds. Other explicit relative singleton 1904 `>=` bounds
require loss permission. Per-cell blank checks track copies and inserts within
255 characters.

| 1904 DATE interval, either bound order | Blank policy |
| --- | --- |
| Two absolute sheet-qualified cells, or one and a decimal literal at least 1 | Either |
| Two decimal literals at least 1 | Deny |
| First-day fraction or signed midnight with another literal or absolute sheet-qualified cell | Either. Calc treats `+0` and `-0` as explicit midnight. |

Mixed DATE intervals need automatic Calc A1, a base below row 1 and right of
column A, one fixed sheet-qualified cell and one fully relative cell.

| Relative DATE bound | Eligible intervals |
| --- | --- |
| Same-row adjacent | 1904 single cells and single-column groups. The default calendar also accepts single cells with a fixed foreign bound and blanks denied. |
| Farther along the same row | Either calendar with a fixed foreign bound and blanks denied. |
| Earlier row | Blank-denied 1904 single cells and single-column groups with a fixed foreign bound. Both operators track copies, axis inserts and renames using the source sheet for relative geometry. |
| Later row | One 1904 cell with a fixed foreign bound and no competing row-offset interval. Blank-denied inclusion and exclusion track a same-column or diagonal bound. Blank-allowed inclusion tracks a bound two columns left and one or two rows down, or two columns right and one row down. Either bound order supports copies, source-axis inserts and renames with loss permission. A copied rule keeps using the source geometry to measure its offsets. |

Blank-denied 1904 `notBetween` singletons with a fixed foreign cell sort adjacent
bounds in either order. Other adjacent 1904 exclusions can accept in-range values
in Excel when their bounds reverse. At the 1904 origin in the later-row profile,
Excel can reject logical values inside an inclusion, accept them inside an exclusion,
or reject stored errors that Calc accepts. Default-calendar 0, 59, 60 and 61 stay
numeric. Competing declarations can keep singletons and 1904 earlier-row bounds
on ordinary mapping.

Absolute local singleton DATE and TIME comparisons keep the blank flag through
cross-sheet copies and reopen. A failing computed DATE bound counts as zero beside
a fully relative cell in either order when blanks are denied. Singleton TIME accepts
fully relative local bounds on any row and can pair them with literals within
formula limits.

In automatic Calc A1, the TIME intervals below track copies, axis edits and sheet
renames in either calendar, with loss permission. Fixed foreign bounds keep their
sheets. Stored-error handling can differ by editor.

| TIME interval | Bounds and limits |
| --- | --- |
| Blank-denied singleton | A fully relative adjacent cell and a fixed foreign cell. Both operators sort times on the same day. Legacy DATE declarations can coexist in the default calendar. In 1904, an untracked DATE row offset disables tracking if bound on any sheet. Competing TIME declarations can also disable singleton tracking. |
| Multi-row group with fixed bounds | Distinct fixed bounds on other sheets allow both blank policies. Single-column groups also accept bounds above or below on the authored sheet, and `between` can straddle the group. Straddling exclusions use ordinary mapping. Calc can check a neighboring row after deletion. Same-sheet bounds above follow native Excel edits. Descending, blank, error or deleted bounds can change results. |
| Blank-denied multi-row group with a relative bound | A fixed foreign cell and fully relative same-row bound in either order, outside any multi-column recipient. Calc can differ before reopen and then treats deleted fixed bounds as zero. A wide inclusion can accept `FALSE` at zero beside a preceding blank and numeric foreign bound. |

**Grouped relative intervals**

Grouped TIME and default-calendar DATE track row and column inserts under
automatic calculation with two fully relative bounds and the first group
cell as base. Same-row TIME also tracks copies. Calc A1 supports the 1904
profiles below.

| Bounds relative to the group | `between` | `notBetween` |
| --- | --- | --- |
| Above-left and below-right of a multi-row group | Either blank policy | Allow. Default-calendar Calc A1 also permits denial if both translated ranges stay outside the group. |
| Above-right and below-left, outside a multi-row default-calendar Calc A1 group | Either | Either |
| Both above a multi-row group in the caller's column | Allow, or deny in default-calendar Calc A1 | Deny, or allow in default-calendar Calc A1 |
| Both below a multi-row group in the caller's column, default-calendar Calc A1 | Either | Either |
| Above and below a multi-row group in the caller's column, with disjoint group and translated ranges | Calc A1 DATE or TIME, either calendar and blank policy, with loss permission | Same as `between` |
| Opposite sides of a multi-column group on the base row | Allow. Calc A1 DATE also permits denial. | Calc A1 with either blank policy and both translated ranges outside the group. TIME and 1904 DATE qualify. Default-calendar DATE needs multiple rows. |
| Same row and side of a multi-column TIME group, with disjoint group and translated ranges | Calc A1, either calendar and blank policy | Same as `between` |
| Same row and side of a DATE group, with disjoint translated ranges | Calc A1, any multi-cell group, either calendar, blank policy and bound order | Same as `between` |
| Opposite sides on the same row, one column across multiple rows | TIME, either blank policy | Calc A1 DATE or TIME, either calendar and blank policy |

Same-side DATE requires loss permission. In both calendars, inclusion needs
translated bounds outside other bindings of the rule. Default-calendar
Calc A1 accepts either order or shared row or column spans if both ranges
stay outside the group. Calc A1 1904 `notBetween` also accepts two same-column
bounds above or below outside the group, with either order and blank policy.
Tracked bounds treat blanks and errors as zero, reject numbers against text
and retain day fractions. Text and stored errors vary by editor. Excel edits
are unverified for same-side and above/below two-relative-bound profiles.

With automatic calculation, singleton DATE and TIME comparisons can fix
one axis and follow the caller on the other, including cross-sheet copies.

| Comparison | Mixed-axis behavior |
| --- | --- |
| Less-than | Can fix the row. Rejects numbers against text. |
| Greater-than-or-equal | Can fix the column. Treats `#N/A` bounds as zero. |
| Both above | Either axis in default-calendar A1, with shorter guards when needed. |
| Calc greater-than, equal, not-equal | Either axis with zero relative displacement. Greater-than rejects numbers against text. Equality treats numbers as unequal to text, including formula-empty text. |

Errors count as zero within the 255-character guard limit. Other mixed
offsets use native references. Singleton TIME `between` with a fixed local
axis needs the default calendar, automatic Calc A1 and loss permission.
With blanks denied, the lower bound is earlier and fixes a column to the
left, and the relative upper bound is to the left on a later row. With
blanks allowed, the upper bound fixes a row below and to the left, and the
relative lower bound is earlier and farther left. A workbook name tracks the
fixed axis on the recipient sheet. Excel blank and typed decisions after
edits are unverified.

**Lists**

Literal lists keep order, duplicates, empty and formula-like text, punctuation
and Unicode in collision-free very hidden sheets, up to 1,048,576 items and
32,767 UTF-16 units each. Live lists accept one area or supported name,
including relative, whole-axis and cross-sheet references. Cells and vectors
can stay inline. Unqualified areas follow the caller. Lookup uses caller
coordinates on an existing base sheet, defaulting to A1 on the first sheet.
Undefined references stay unresolved. Named blanks can bypass Excel checks.
Relative sheet displacement and multi-sheet areas require loss permission.

| List source | Binding and copy behavior |
| --- | --- |
| Hidden absolute cells and vectors | Direct absolute vectors accept ODF `none` or Calc `no`. With Calc `no` and blanks denied, unshadowed workbook names can bind absolute cells or vectors, including a one-hop fixed foreign alias. |
| Typed hidden foreign row or column | Needs loss permission, Calc `no`, allowed blanks, a displayed Stop alert, an explicit receiving sheet and automatic calculation. For direct absolute vectors with 2–16,384 entries, reserves round up to 48, 96, 256, 1,024 or 16,384. Excel requires `XMATCH`. Numbers and text stay distinct. Overflow rejects nonempty entries. A missing source admits only physical blanks. Rows of any size and columns over 1,024 entries admit formula-empty text only if the source has a blank or empty formula result. Larger authored columns use typed Excel spills up to the worksheet row limit. |
| Hidden named foreign vectors, blanks allowed | Calc `no` needs an explicit A1 base and loss permission. A worksheet-local binding can follow up to three aliases to a fixed foreign vector, including a direct unshadowed workbook range at the final hop. Workbook aliases can follow up to 64 unshadowed names. The projection reserves 16,384 entries. |
| Hidden caller-row or caller-column vector | With Calc `no` and blanks denied, the caller follows a local span of fixed columns or rows. Fixed-band edits and deletion follow the original sheet. If a shown rule shares a caller-row vector's original column band, both keep direct ranges with loss permission. |
| Inline `TRANSPOSE` with Calc `no` | One direct absolute vector of at least two cells. An absolute rectangle on an explicit sheet needs loss permission, an explicit base and denied blanks. Showing the list can change order and captions. |
| Rectangles | Automatic calculation uses `TOCOL` to flatten in row order. Numbers display in General. Direct caller-sheet copies need destination coverage. Explicit sources stay fixed. Computed lists can keep the original sheet. |
| Fixed rectangles with loss permission | Fully absolute rectangles track insertion within 256 initial cells. Direct ranges on explicit sheets, unshadowed workbook names and aliases, and worksheet-local names and one-hop aliases qualify. Identical direct sources share a projection. Copied names track edits or rebinding. Other recognized fixed bindings warn and are omitted. |
| Workbook-named vector with fixed sheet and column | Relative row endpoints follow the validated row on the source or another binding sheet, including copies within that sheet. Name edits and sheet renames stay live. |
| Workbook-named vector with fixed source row | Relative column endpoints follow copies. Source-row edits stay live in a single-sheet workbook or on one other sheet using the direct name. Distinct rules on receiving sheets can share disjoint bases if each caller column is a range endpoint. Direct worksheet `SUM` and scalar `INDEX` stay live. Retargeting must keep column offsets. Other shared consumers and aliases use ordinary mapping. |

Hidden fixed Calc rectangles need a foreign A1 base. They permit 64 unshadowed
workbook aliases with Calc `no` and allowed blanks, or two in other profiles.
Physical blanks qualify. Formula-empty text needs an empty source slot. Calc
can drop copied local qualifiers on save. With blanks allowed, retargeting
past 256 rectangle cells or 16,384 vector entries rejects nonempty entries.
Larger Calc `no` rectangle retargets with blanks denied can need reopen.
Insertions can affect other projections.

Excel rectangle spills resize to the row limit and can accept denied blanks
or differ on Booleans, zero, one and errors. Chains up to 64 aliases track text
and blank copies, axis inserts, renames and rebinding through reopen. Fixed
worksheet-local lists track same- and cross-sheet copies, renames and
retargeting independently of destination rules.

`OFFSET` needs one dimension fixed at one. `INDEX`, `IF` and `CHOOSE` return
cells, vectors or caller-relative rectangles. Names follow rule scope.
Relative inputs and `INDEX` positions follow the validated cell. `OFFSET`
anchors and one-axis `INDEX` retain ranges and aliases. Selector lists,
inline `OFFSET` geometry and projected `INDEX` positions allow one `LET`
scope each. Inline `LET` with fixed-sheet relative coordinates needs loss
permission. Out-of-grid rectangles give `#REF!`. Other out-of-grid bindings
may need loss permission.

Lossy inline `FILTER` requires automatic calculation and two absolute
vectors of 2–256 cells on one or two sheets, with matching orientation,
length and starting row or column. Fallbacks admit literal text, finite
signed decimals and `TRUE()` or `FALSE()`. Empty fallback text requires
denied blanks and admits formula-empty text. Zero matches without fallback,
mask errors, mismatched edited lengths, reserve overflow or more than one
extra source cell reject nonblank entries. Named `FILTER` is unsupported.

Sorting keeps a one-cell dropdown live for a direct cell or up to 64
unshadowed workbook aliases to an absolute cell on an explicit sheet.
Name edits stay live while the terminal binding stays one cell. A physically
blank alias can display zero in Calc and an empty caption in Excel. With loss
permission, one worksheet scope can bind a fixed cell directly or through
up to three aliases in that same scope. Calc can accept zero and stored errors
with a blank source cell where Excel rejects them. Calc can strip worksheet
qualifiers when resaving XLSX, causing Excel to reject valid choices after
reopening. Other sorted lists retain authored order with a warning.

Rich messages and macros require loss permission. UTF-16 limits are 32 for
titles, 255 for prompts and numeric operands, 224 for errors and 8,192 for
formulas. Adjacent bindings share rectangles, including full-grid blank
rules. Missing or duplicate IDs, invalid flags and late definitions fail.
Lossy conversion omits unsupported rules with a diagnostic.

### Filters

Representable database names become defined names. AutoFilter accepts one
row-oriented rectangle with headers per sheet. Zero-based fields use AND.
A field accepts two same-type comparisons or OR text selections. Numeric
and text comparisons, begins/contains/ends and their negations, and
empty/nonempty tests qualify. Selections override condition attributes.
Literal wildcards are escaped.

Cross-column OR, excess clauses, case-sensitive text, regex, ranking, advanced
or copy filtering, deduplication, extra ranges, headerless or column filtering,
and mixed, temporal, Boolean, error or merged domains require loss permission.
Unsupported predicates are omitted whole. Buttons can survive. Sorting,
connections and subtotals have separate diagnostics. Caches accept text or
float/percentage/currency.

Criteria set `filterMode` independently of visibility. Hidden rows outside
the range and repeats spanning its boundary keep manual flags with warnings.
Collation and coercion vary by editor. Structured tables are outside the profile.

## Printing and views

### Print layout

Table, master and page styles inherit within a part. Print settings keep absolute
single-sheet area unions, paper, orientation, margins, page order, first page,
centering, grid, headings, end comments and contiguous top or left titles.

| Layout | Support and limits |
| --- | --- |
| Paper and margins | Margins default to zero, or 2 cm for referenced Calc layouts without workbook defaults. Decimal-inch sizes include A2–A6, ISO B4/B5, JIS B5/B6, C3–C6, C65, DL and #9–#11 envelopes. Standard sizes also identify #9–#12 and #14. |
| Breaks | `fo:break-before` and `fo:break-after` inherit, repeat and reset with `auto`. Adjacent declarations share a full-axis break. Grid edges skip empty pages. Breaks survive style edits. Fitting can suppress them. Excel/XSD limit breaks to 1,024 per axis. SDK limits are 1,022 rows and 1,023 columns. Column flow needs permission. |
| Pagination | Integer scales 10–400%, independent or one-page fitting, and first-page/fit counts through 32,767. With permission, total 2 fits an explicit multirow column one wide by two tall on portrait Letter without printed notes, headers or footers. Other totals use 100%. Rounded/clamped scales, side layouts, master sequences, separate display/graphics policies and custom sizes need permission. Excel ignores custom sizes. |
| Header and footer variants | Rich aligned multiline content, first/even, blank and ordinary fallback. Disabled empty variants share the ordinary story when both roles use it. Excel may show lines Calc clips. |
| Header and footer height | Fixed height reserves scaled margins and gaps even for blanks. Fitting needs permission. Automatic height uses the larger minimum or gap. If both are zero, an ordinary single line reserves its largest font at 100% without fitting. Edits can reflow. |
| Fields | Live page number/count, sheet name, file name/path and plain date/time. Calc's generated two-decimal style stays live with canonical date or nanosecond time caches. Fixed, adjusted, unknown, formatted or explicit fields keep caches with a warning. |
| Header and footer formatting | Calc automatic styles keep `101% 58%`, `-101% 58%`, `0% 100%`, transparent backgrounds and image resets. Other positions, Latin fallback for live names and dates, fractional sizes, automatic color, images, tables, dynamic size/spacing, borders and painted backgrounds need permission. Encoded variants allow 255 UTF-16 units, with truncation at command or scalar boundaries. |

Calc print titles use a diagnosed snapshot if they fit and start without `+` or
`-`. Supported characters are printable ASCII, Latin-1, Latin Extended A/B/Additional
letters, en/em dashes, curly double quotes and ellipses. Other titles retain
diagnosed literal or cached values.

Printer defaults accept empty `PrinterName` and `PrinterSetup`, enabled
`AllowPrintJobCancel` and disabled `PrinterPaperFromSetup`. Other values require
permission.

### Saved views

Views retain selections, scroll, origin-relative freezes, preview, zoom and grid, header,
zero, outline and tab flags. Fixed heights include empty rows. Dynamic fitting and conflicting
view/print zero flags need permission.

| Setting | Mapping and limits |
| --- | --- |
| Panes and zoom | Movable panes keep origins, active pane and positive twips per axis. Page-break preview uses sheet zoom. Legacy pixels, mixed freeze/split and other preview splits use active-pane scroll with permission. Default zoom is 100% (60% preview), with warned clamps to 10–400%. |
| Outlines | With permission, row groups keep cells, formulas, visibility and seven levels. Boundaries and collapse can differ. Column groups keep definitions and visibility, with a warning for lost controls. |
| Active and hidden tabs | Hidden sheets retain cells and references. A hidden active tab selects the next or nearest preceding visible tab. An omitted active tab selects the first visible tab. All-hidden workbooks open the first tab with permission. |
| Tab colors | Inherit table-style colors, including black and the older OpenOffice spelling. Conflicts keep the standard color with loss permission. |
| `ShowPageBreaks` | Independent sheet guides. Excel pagination queries can initialize them. Calc drops the hide flag on resave. View-scoped flags require loss permission. |
| `GridColor` | 24-bit RGB and `-1` resets in a 64-color palette. Visibility, cell RGB and automatic foregrounds stay independent. Other alpha colors require loss permission. |
| `VisibleAreaLeft/Top/Width/Height` | Embedded window on the first view's sheet. Twip-rounded widths and cached heights include blank repeats and hidden dimensions. RTL mirrors horizontal offsets. Missing/zero dimensions use defaults. Partial cells snap with a warning. Unknown or out-of-space geometry requires loss permission. Out-of-bounds rectangles fail. |

View flags require unique typed Booleans. Unmapped keys or registries are diagnosed.

### Workbook settings

Excel A1 string references and scalar worksheet `INDIRECT` stay active. Calc's combined A1
mode accepts both sheet separators. Other editors can reject dots. Excel R1C1 uses explicit
R1C1 arguments in scalar `INDIRECT` and generated references. Other modes need permission.

| Setting | Mapping and limits |
| --- | --- |
| `ScriptConfiguration` | Workbook (`*doc*`) and sheet `CodeName` separate from display names, up to 31 UTF-16 units. Empty/unassigned names stay absent. Incompatible or case-colliding names warn and are omitted. Missing sheet bindings, duplicates and malformed scalars fail. Macro projects are unsupported. |
| `LinkUpdateMode` | Never (0), automatic (2), application-selected (3). Prompt (1) keeps application selection with permission. Conversion leaves links unopened. Calc reports application selection on import. |
| Resolution and saving | Nonpositive `ImagePreferredDPI` disables resolution. Native saves disable `EmbedFonts`, `IsDocumentShared` and `EmbedOnlyUsedFonts`, enabling the three script selectors. Positive DPI, opposite settings and embedded fonts need permission. |
| `LoadReadonly` | Independent of modify verification, protection and calculation. Nonzero legacy 16-bit `ModifyPasswordHash` keeps `Unknown` verification. Zero omits it. Other forms keep the recommendation with permission. Cells stay unencrypted. |

[Editor save settings](properties.md#editor-save-settings) and [package previews](properties.md#package-thumbnails).

## Properties

Optional `meta.xml` preserves core, application and custom properties and saved statistics
independently of cell values and caches. [Property mappings](properties.md)

## Limits and evidence

Unmapped drawings, charts, objects, parts and extensions need permission. Invalid merges and
unsupported scalar domains fail in either policy. [Loss handling](../README.md#loss-handling)

See the shared [failure outcomes](memory.md#streams-and-outcomes),
[working sets](memory.md#what-the-library-admits), [delivery checks](qualification.md)
and [reference evidence](conversion-baseline.md#report-separate-evidence-levels).
