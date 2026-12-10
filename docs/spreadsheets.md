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

Cents use two decimals. Matching signs share precision, grouping and explicit
locale symbols unless stated otherwise. Named red parentheses need equal
explicit symbols. Exact zero defaults to the nonnegative picture.

Grouped automatic pairs need one scope and permission for separators. They
keep whole amounts and cents in these profiles.

| Locale | Marker and negative section |
| --- | --- |
| en-CA, en-NZ, en-HK, en-JM, en-TT | Tight explicit dollar prefix, plain or red leading minus. |
| en-PH, en-BZ, es-HN, zh-SG | Tight `Php`, `BZ$`, `L` or `S$`, plain or red leading minus. |
| es-CO, es-UY, es-PY, es-GT | Tight `$`, `₲` or `Q`, plain or red parentheses. |
| es-PE, es-BO, es-CR, uk-UA | Plain or red negatives. `S/-`, leading minus with spaced `Bs` or `₡`, or leading minus with spaced `грн.` suffix, respectively. |
| en-ZA | Worksheet `R` with space in positives, tight `R-` in plain/red negatives. All pictures in this row need separator loss permission. |
| zh-CN | Worksheet tight ￥ (U+FFE5) with plain/red leading minus and matching explicit zh-CN symbols. Calc can use the column-default font on XLSX resave. All pictures in this row need separator loss permission. |

The next three worksheet profiles keep whole amounts and cents with grouped
automatic or ungrouped named pictures, except as specified.

| Locale | Sections and named variants | Additional separator loss |
| --- | --- | --- |
| fr-CA | Spaced `$` suffix, plain/red leading minus. Ungrouped named red parentheses allow numeric zero, whole-amount dash before `$` or bare cent dash. | Grouped or cent minus, or named cent dash in Excel |
| pl-PL | Spaced `zł` suffix, plain/red leading minus. Named cents with either grouping allow red parentheses and numeric zero or en dash before `zł`. | Grouping or cents |
| es-AR | Tight `$`, plain/red parentheses, matching explicit es-AR symbols. | Grouping or cents |

| Locale | Other currency profiles | Additional separator loss |
| --- | --- | --- |
| en-US, en-GB | Cents can reserve closing-parenthesis width in nonnegatives. Named grouped British cents also allow a bare exact-zero en dash. | — |
| en-GB, en-IE | Leading £ on ungrouped pounds or cents with either grouping. Leading € on Irish cents with either grouping. | — |
| en-AU, cs-CZ | Whole amounts and cents with plain/red leading minus. Tight `$` or spaced `Kč` suffix, respectively. Matched signs share scope. | Grouping or cents |
| en-AU AUD | Named ungrouped whole amounts with matching explicit en-AU `$`, red parentheses and numeric zero. Excel keeps inherited picture edits live for named cells and named column defaults. Calc XLSX saves fix the inherited picture as direct cell formatting, so this inheritance requires loss permission. | — |
| ar-AE AED, ar-EG EGP, ar-MA MAD | Grouped automatic or named worksheet whole amounts/cents with matching currency selectors and precision. RTL-marked prefixes take an ordinary space. A trailing space and minus can be red. Calc XLSX resave can alter grouping/precision. | All |
| en-CA, es-MX | Leading local dollar/peso on cents with either grouping. Named en-CA worksheet whole amounts/cents keep red parentheses and numeric zero or dollar plus en dash. Cents can reserve closing width in positive/zero sections. | — |
| de-CH | Spaced `CHF` and cents. Named red parentheses allow independent grouping and `CHF –` at zero. | Grouping or named dash |
| es-ES, el-GR, fi-FI, hr-HR, sk-SK, sl-SI, et-EE, lt-LT, fr-BE, pt-PT, de-LU | Named grouped cents, red leading minus, spaced explicit € suffix, numeric zero or en dash. | All |
| it-IT, lv-LV, nl-BE | Named grouped cents with spaced € prefix, matched symbols and red minus. Minus before € in it-IT, after the space in lv-LV and nl-BE. | All |
| de-DE, de-AT | € suffix after one space. Named cents match sign/currency locales, with red parentheses and numeric zero or en dash before €. | German cents and named Austrian cents |
| nl-NL | Named cents with leading € and ordinary space, plain/red trailing minus, matched grouping and explicit nl-NL symbols. | All |
| da-DK, nb-NO | Named cents. Spaced Danish `kr.` takes red parentheses, either grouping and `kr. –` at zero. Spaced Norwegian `kr` takes red leading minus, matched grouping and `kr –` at zero. | All |
| pt-BR, sv-SE | Cents with either grouping, zero en dash or nonnegative picture. Brazilian `R$` uses matching ordinary/no-break space. Swedish trailing `kr` keeps red parentheses and independent grouping. | All |
| es-CL, id-ID | Whole amounts with matched grouping and explicit CLP/IDR in one scope. Tight Chilean `$` takes space and minus on red negatives. Tight Indonesian `Rp` takes plain/red parentheses. | Grouping |
| tr-TR, ru-RU, ms-MY | Whole amounts/cents, matched signs in one scope. Leading minus with tight `₺` (red only), spaced `₽` suffix or tight `RM` (plain/red). | Grouping or cents |
| vi-VN | Named ungrouped whole amounts with red parentheses and tight/spaced `₫` suffix. Ordinary/no-break space. Numeric zero or en dash with spaced suffix. Grouped whole amounts need ordinary space and matching numeric zero. | Grouping |
| fr-FR | Ungrouped whole euros allow a bare exact-zero en dash. Ungrouped cents keep red parentheses and spaced € suffix. Named cents with either grouping allow numeric zero or en dash with that suffix. Differential formats need permission. | Euro cents in Excel |
| ja-JP | Whole yen, Western digits, leading ￥ (U+FFE5), either grouping and optional zero en dash. Differential formats need permission. Matched whole signs in one scope allow tight ￥ and plain/red leading minus. | Grouping for leading minus |
| he-IL | Whole amounts/cents with matched signs in one scope. U+200E before ₪, then one ordinary space before the minus in plain/red negatives. | Grouping or cents |
| ko-KR | Named whole amounts, leading fullwidth won (U+FFE6) or narrow won (U+20A9), red parentheses and zero en dash. Tight, ordinary space for ungrouped amounts, NBSP for grouped. Tight ungrouped allows numeric zero. Excel uses configured grouping. Calc narrow-won identifiers retain glyph and record `KRW` in the source-value extension. Differential formats need permission. | — |

Other conditional/colored styles, unmapped locales, automatic ordering and
implicit currency symbols need permission. Limits are 30 digit/decimal
positions, seven fractional second digits, 255 characters per code and 200
custom codes per workbook. [Excel number formats](https://support.microsoft.com/en-us/excel/get-started/available-number-formats-in-excel).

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

Fixed denominators 1–32,768 and variable maxima of 1–30 explicit nines.
Alignment, whole padding and grouping vary independently. Omitted
`min-integer-digits` selects improper form. Zero keeps an optional whole part.
Sign pairs share picture/locale unless specified.

| Profile | Editable pictures and limits |
| --- | --- |
| en-US, en-GB, fr-FR | Mixed or improper with two or three matching optional slots per side. Mixed `# ?/8`, `# ?/16` and `# ??/32`. British/French mixed two-slot pairs can share ` ft`. |
| de-DE, es-ES, it-IT, nl-NL | Ungrouped `# ??/??` and `# ?/16`. es-ES also takes `# ???/???`. |
| Grouped en-US, en-GB | `#,##0 ??/??` or `#,##0 ???/???` with optional matching ` ft`, plus `#,##0 ?/8` and `#,##0 ???/100`. |
| en-US worksheet | `# ??/??` capped at 99, blue negative parentheses. Matched named `value()>=1` with red parentheses below 1 needs permission in differential formats. |
| ar-SA worksheets, lossy | Named Arabic-Indic `# ??/??`, red parentheses, equal widths or one digit each in the negative numerator/denominator. Excel can show Western zero or vary alignment/rounding. |
| en-US, nl-NL worksheets | Cap 99 for nonnegative, 999 for red negative. Differential formats need permission. |
| Fully zero-filled numerators | Two/three digits in mixed/improper en-US/en-GB/fr-FR or grouped en-US/en-GB. Matched ` ft` in two-digit grouped English or ungrouped mixed British/French. |
| Other lossy worksheet pairs | Red parentheses in it-IT improper `??/??` and de-DE grouped `#,##0 ??/??` capped at 99. Named en-US nonnegative sixteenths with red negative thirty-seconds. Matched named en-US mixed sixteenths allow two zero-filled numerator positions. Excel can vary zero padding/midpoints. |
| Lossy named grouped variable pairs | Worksheet caps 99/999 with red negatives. Optional or zero-filled numerators take ` ft`/` m` in de-DE/fr-FR, ` m` in en-GB or ` ft` with three zero-filled digits. es-ES/it-IT/nl-NL take ` m` with optional numerators. |
| Lossy named grouped fixed pairs | de-DE/en-GB/es-ES/fr-FR/it-IT/nl-NL `#,##0 ?/16`, `#,##0 ??/32`, `#,##0 ??/64` and `#,##0 ?/8` keep red negatives and optional matching ` ft`/` m`. British red eighths need a suffix. `#,##0 ?/4` keeps matched signs in de-DE without a suffix or en-GB with optional matching ` ft`/` m`. |

Named en-GB `# ?/4` and pt-BR `# ?/16` keep matched red parentheses with
permission for Excel blank padding and Brazilian midpoint rounding. Ungrouped
British quarter midpoint behavior in Excel is unverified.

Ungrouped en-US worksheet formats allow two blank whole slots, with optional
matched signs. Fixed sixteenths take two optional numerator slots. Red negatives
in `?? ??/??` and `?? ???/???` and blank-whole differential pairs need permission
for near-zero rounding. In Calc fixed fractions, maximum numerator width equal
to explicit minimum is redundant.

Extended zero-filled numerators need explicit minima and worksheet caps 99/999,
with optional leading slots for maxima through 30. Other zero-filled denominators,
grouped signs and suffixes need permission, including en-US `# ??/00` capped at 99.

| Lossy fallback | Result |
| --- | --- |
| Explicit maximum through eight digits | Widen to same-width all-nine if needed. One warning covers widening, excess denominator clipping or both. |
| Omitted maximum, explicit numerator minimum 0–30 and denominator minimum 0–8 | Report finite maximum 9–99,999,999. A zero denominator minimum keeps one optional slot. |
| Other unsupported maxima/padding | General or, for fixed denominators, omit excess padding. |

Excel and Calc can differ on grouped fixed pictures, midpoint ties, near-zero
fractions, negative zero and large improper numerators. Padding/rounding change
display independently of values, caches and units. Calc uses General at 9–18 digits
and 19–30 in XLSX, and one-digit fractions at 19–30 in ODS. Editors can ignore style
scope.

## Styles and geometry

Within the declaring part and family, styles resolve through cell, parent, row,
column and family default. Omission continues lookup. `normal`/`none` reset.
Missing references and cycles fail. Flattening keeps gallery names and styled
blanks. With permission, inherited Western weight between nondefault named
styles becomes fixed.

Named Calc row defaults take precedence over column defaults for Western face,
size, weight and posture. Explicit named cell owners use their style or the cell
default, including weight/posture when columns supply bold or italic. Cells based
on the column's name can inherit it. Unstyled cells can follow a complete named
row font or a complete Western-only named column font, including blank cells of
the column. Partial row fonts and direct font overrides retain resolved values.

A directly applied named Calc style based on empty Default keeps complete Western
fonts live on General numbers if the cell font matches, with no row competition or
direct Asian/complex properties. Its en-US `0.00` and `#,##0.00` pictures keep the
font live and display intact with permission. Below, two-decimal pictures mean
those two formats.

| Owner and cell | Independent local properties |
| --- | --- |
| Complete Western-only font, direct automatic child | Opaque fill, fixed centered alignment and colored thin top border (other edges clear), alone or combined. A font-only owner also permits either local two-decimal picture. Literal General or supported fixed-decimal numbers can use a full thin box with local fill/centering. The box can clear the top if the owner has no border. |
| Western-only font, more literal pictures | A literal percent can keep en-US `0.00%`. A USD literal can keep the grouped en-US dollar-and-cents picture as its only local style change. A typed civil date can keep local en-US `yyyy-mm-dd` with optional fill, alignment/top border. Date-times, date formula results and inherited date pictures keep resolved formatting. |
| Western-only font, cached numeric formula | General or either local two-decimal picture and independent appearance. Add, subtract, multiply or divide two local cells or one and a numeric literal. Other formula shapes, direct font overrides and row styles keep resolved formatting. |
| Complete font in all three scripts | With permission, General stays live in Western and freezes Asian/complex fonts. A direct automatic child of a font-only owner can keep fill/centering alone or together, or a colored thin top with the other edges clear. Either local two-decimal picture allows the same combinations as Western-only. |
| Only Western face and weight | With permission, both stay live on directly styled General numbers. Size/posture follow empty Default. |

With permission, literal numbers can follow a complete Western-only owner with
a supported two-decimal picture and either opaque fill or colored thin top,
bottom or horizontal-pair borders. Other edges must be clear. At least one direct
automatic child keeps a qualified local picture, fill or border. A distinct
picture can combine with either appearance.

| Named border or fill | Additional local edits |
| --- | --- |
| Thin top | Add a colored thin bottom with a distinct thin top. |
| Thin bottom | Change the bottom with other edges explicitly clear, or pair a distinct bottom color with a local thin top. An initially equal local bottom can stay independent through an indexed color. |
| Thin horizontal pair | A distinct pair can add a colored thin right edge, thin left edge or both thin sides. A left-only addition keeps the right edge clear in XLSX. Calc can display a subsequently added named right edge after ODS save/reopen. |
| Thin top, bottom or horizontal pair | Local opaque fill keeps named font and border editable. |
| Opaque fill | Full local thin box. Calc follows the named fill on first XLSX open and can fix it as direct paint on resave. |

An initially equal thin bottom reuses an exact workbook palette color when
available. When the last legacy swatch is unused, the workbook can set it to the
authored border color, with a diagnostic for the palette change. Authored grid
colors retain their palette positions. With no available color,
the cell keeps resolved formatting. A Calc save before a named edit can turn the
indexed color into literal RGB. Excel can then merge the direct border into its
named owner.

Partial/clear local borders, equal top-only borders or horizontal pairs, equal/clear
fills, equal pictures and named descendants fall outside this scope. The
indexed-bottom profile covers colors that start equal. Named picture/fill edits
follow through Excel reopen and can become direct formatting
on Calc XLSX save. Thin border colors stay live through the qualified named edits.
Changes to line class, width or other edges are outside the profile.

Roman, swiss, modern, script and decorative hints share matching scoped faces.
Direct hints need a face on the same element. Face changes clear classification.
With permission, conflicting hints use the alias, and system-family selection,
active pitch, unbound faces, secondary names, quoted internal commas, conditional
family changes and header/footer hints can lose behavior. Explicit/inherited
names survive. Named Calc resets can use the workbook default. Unused faces may
omit family. Known drawing scope and unused aliases can suppress pitch warnings
for empty content-local declarations.

Empty named Calc `Default` can use XLSX `Normal` fonts with local overrides and
a separate East Asian face. Excel Normal edits can update Western runs in mixed
cells. Calc can leave them unchanged.

| Property group | Supported values and bounds |
| --- | --- |
| Fonts and rich spans | Latin, East Asian and complex family/alias, 1–409 pt absolute, bold/italic, shared underline/strike and RGB or automatic color. Family names up to 31 UTF-16 units. |
| Cell formatting | Solid RGB/transparent fill, outer/diagonal borders, left/center/right/justify, top/middle/bottom, wrapping, shrinking and 0–90° or 270–359° rotation. |
| Borders | Solid, dotted, dashed or double at native thin, medium or thick widths. Zero removes. |
| Style tables and lengths | Named styles up to 255 UTF-16 units and 65,490 cell formats per workbook. pt, pc, in, cm and mm, heights up to 409 pt, widths up to 255 default-font units. |

Border shorthands need width, style and RGB. Solid outer borders in [0.255, 0.275)
mm map to thin. Other profiles allow 0.01 pt around 0.75, 1.5 and 2.25 pt.
Wider quantization, independent double widths, padding, language and unmapped
properties need permission. `style:diagonal-bl-tr` and `style:diagonal-tl-br` inherit
and reset separately. Conflicts keep top-left to bottom-right with permission.

`style:text-align-source="fix"` uses paragraph alignment or left. `value-type`
aligns strings left and other fixed scalars (including logicals/errors) right.
The selector and paragraph alignment inherit separately. Omission uses paragraph
or General alignment. Type-dependent formulas use General with permission.
Conditional selectors and rich numeric/logical display also need permission.
Typed caches survive, but edits can lose dormant alignment.

Nested spans inherit/reset from the cell font. Underline type and style inherit
separately. Width `auto` and paint `font-color` use native size and text color.
Separate cell underline paint/thickness need permission.

Script profiles inherit separately and default to Latin. Literal cells, notes
and print text use ODF script classes and scoped aliases. Weak characters follow
the preceding script. Tabs, breaks and unknown recalculated types/values use
Latin. Current run fonts survive, but edits can lose dormant choices. With
permission, names survive and font sources/embeddings are omitted unopened.
One font works on fixed literal pictures. Multiscript fonts, relative sizes and
script overrides on formula results or pictures need permission.

`style:use-window-font-color` selects automatic color independently of inherited
RGB. Full opacity and Calc's zero marker with explicit automatic color are
opaque. Other opacities need permission. False restores inherited RGB or black.
Flattened cell/run/note/conditional styles lose dormant RGB on edits. Automatic
color follows system settings. Dark-background printing remains unqualified.

Rows keep saved heights (including optimal heights), or 15 pt for uncached
explicit defaults. Fixed repeats stay separate. Styled blanks keep formatting
through axis edits. Fixed columns use 1/256-character units and 96-DPI maximum
digit widths for Arial 10/12, Aptos 11, Calibri 11, Times New Roman 11 and Verdana
10 (regular). Other fonts warn and use Arial 10. Visible styled columns with
implicit widths use the 96-DPI native estimate. Named styles keep declared widths.
Excel uses sheet defaults even after unhiding, while Calc can use its application
default. DPI/font substitution affects display. Automatic/relative sizing uses
Arial 10 General with permission.

Table `style:writing-mode` inherits and resets. `lr-tb`/`lr` and `rl-tb`/`rl` set
horizontal direction, `page` follows page direction and omission keeps the
table default. Views use the resolved layout. Addresses, formulas, values, merges
and text reading order stay independent. Vertical/sideways needs permission.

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

Prefixes resolve by namespace. Translation keeps grouping, strings, unions,
intersections and relative, absolute, qualified or whole-axis references.
Repeated cells retain authored addresses. Literals preserve exact binary64
values where Excel would change them. Excel can flush subnormals on
recalculation. [Excel floating-point limits](https://learn.microsoft.com/en-us/troubleshoot/microsoft-365-apps/excel/floating-point-arithmetic-inaccurate-result).

With generated syntax, formulas allow 8,192 characters, 64 nested functions and
255 arguments per function. Invalid grammar/bounds and overlapping repeated
anchors, formulas or merges fail. Dynamic spills and label references need
permission. Fixed arrays, including one cell, keep their rectangle, types and
caches. Results can crop, repeat a singleton axis or fill with `#N/A`. Calc can
display logical array values as numbers and report a numeric `TYPE`.

[finance](#finance) · [text conversion](#text-conversion) ·
[numerals and radices](#numerals-and-radices) · [type and reference tests](#type-and-reference-tests) ·
[arithmetic and arrays](#arithmetic-and-rounding) · [aggregates](#product-sums-and-subtotals) ·
[statistics](#statistical-formulas) · [dates and durations](#calendar-and-duration-formulas) ·
[criteria and lookups](#criteria-and-lookup-formulas) · [names and caches](#defined-names-and-saved-results)

| Basic family | Functions |
| --- | --- |
| Arithmetic and reduction | `SUM`, `AVERAGE`, `MIN`, `MAX`, `COUNT`, `COUNTA`, `COUNTBLANK`, `PRODUCT`, `SUMSQ`, `ABS`, `INT`, `TRUNC`, `ROUND`, `ROUNDUP`, `ROUNDDOWN`, `SIGN`, `PI` |
| Trigonometry | `SIN`, `COS`, `TAN`, `ASIN`, `ACOS`, `ATAN`, `ATAN2`, `SINH`, `COSH`, `TANH`, `ASINH`, `ACOSH`, `ATANH`, `ACOTH` |
| Logic and type | `AND`, `OR`, `XOR`, `NOT`, `TRUE`, `FALSE`, `ISERROR`, `ISERR`, `ISNA`, `ISNUMBER`, `ISTEXT`, `ISLOGICAL`, `ISBLANK`, `ISNONTEXT`, `NA` |
| Text and reference | `LEN`, `LEFT`, `RIGHT`, `MID`, `LOWER`, `UPPER`, `TRIM`, `EXACT`, `REPLACE`, `REPT`, `SUBSTITUTE`, `ROW`, `COLUMN`, `ROWS`, `COLUMNS` |

Default-calendar comparisons and scalar conditionals take cells, literals,
arithmetic, concatenation and single-sheet `INDEX`. Logicals compare as 0/1
and Calc near-equality distinguishes representable integers. Text equality is
case-sensitive by default, order follows locale. Explicit true flags in ordered
text or other equality profiles need permission. Right-hand error wins on two
cell errors. Qualified one-cell arrays can share comparisons or positions
across branches. `AND`/`OR` keep eager errors.

| Branch | Qualified behavior |
| --- | --- |
| `IF` | Lone condition returns a logical, omitted third gives `FALSE`, explicit empty arm gives zero. Calc keeps mixed types for cell comparisons with numeric literal magnitude ≥`1E-280` and one generated scope. |
| `CHOOSE`/`IFERROR`/`IFNA` | Scalar choices can keep text, logicals and blanks. `IFNA` falls back on `#N/A`. |
| `COM.MICROSOFT.IFS` | Up to 127 scalar pairs, false for omissions. Text coercion qualifies for one direct-cell condition or up to two plus `TRUE()`, with literal or supported error results. Empty/unknown text gives `#VALUE!`. Two cell/number equalities then `TRUE()` share bindings with scalar literal/qualified error results. Second comparison runs only if first is false. |
| `COM.MICROSOFT.SWITCH` | Up to 126 scalar pairs and a default. Direct-cell selectors and numeric literal keys can use locale-dependent spelling at one site, preferring a whole-cell call, unchanged three-argument scalar `IF` arms, then complete scalar `POWER` operands. Blanks fall through, logicals match 0/1. Spelling covers Calc en-US/cs-CZ and Excel with a decimal point. |

Other `IFS`/`SWITCH` use native coercion, including ambiguous, rewritten or
overlength spelling conversions. Unmapped omissions and unreduced ranges need
permission.

Default-calendar worksheet `INDEX` feeds `ABS` and scalar arithmetic from one sheet,
intersecting the caller. Standalone `INDEX` in `SUM` reads columns, counts logicals,
skips text and retains errors. Positions truncate within signed bounds, with
zero/omission freeing an axis. Cell/literal arithmetic coerces numeric, logical,
ISO date and clock text. Outside qualified selectors, Excel can choose a
different position for numeric text near integers.

Worksheet, defined and authored-array `OFFSET` take live names, nested `OFFSET`,
same-sheet ranges/intersections and reference-form `INDEX`/`IF`/`CHOOSE`. `INDEX`
also takes same-sheet lists and two-argument row-vector selection. Reference
branches need scalar selectors and contiguous choices. `IF` can choose `#N/A`.
Scalar/disjoint anchors need permission. Calc near-integer rounding applies to
positions. Empty offsets give zero, omitted/empty sizes use anchor size, and
explicit sizes must round positive. Calc checks direct-reference/literal coercion
in reverse argument order.

Logical `OFFSET` array results become 1/0. Selected physical blanks can stay
empty in Calc and recalculate to zero in Excel. Authored-array `SUM`/`SUMPRODUCT`
count logicals, skip text, retain errors and give `#VALUE!` for invalid geometry.
Other array consumers or formulas needing multiple generated scopes need
permission. See [validation](#validation) for list sources.

### Finance

#### Scalar cash flow and depreciation

Default-calendar scalars can use one-sheet `INDEX` with caller intersection.
Multi-area choices need permission.

| Functions | Inputs, defaults and errors |
| --- | --- |
| `FV`, `PV`, `PMT` | Scalar rate, periods and amounts. Balance/timing default to zero, nonzero timing pays at period start. `PMT` needs positive periods. Undefined powers/range overflow give `#NUM!`. Direct multi-cell areas and reference operators need permission. |
| `IPMT`, `PPMT`, `ISPMT` | `IPMT`/`PPMT` take fractional payment periods from one through last, otherwise `#VALUE!`. `ISPMT` takes signed or fractional periods, full principal at period zero, `#NUM!` at zero total periods. |
| `SLN`, `SYD` | Signed/fractional lives and periods. `SLN` gives `#DIV/0!` at zero life, `SYD` gives `#NUM!` at 0 and −1. |
| `DB`, `DDB`, `VDB` | `DB` rounds rate to three decimals, life ≤1,200 and defaults to 12 first-year months. `DDB` defaults to factor 2 and accepts fractional periods within life and salvage. Empty options give `#VALUE!`. `VDB` takes fractional lives/interval boundaries and negative salvage, with factor 2 and straight-line switching by default. |
| `CUMIPMT`, `CUMPRINC` | Approximate floor on inclusive bounds, positive rate and present value, timing 0 or 1. Blank cells give zero, empty arguments `#VALUE!`. |
| `EFFECT`, `NOMINAL` | Periods ≥1 before approximate floor. `EFFECT` allows zero rate. `NOMINAL` gives `#VALUE!` for nonpositive rates. |
| `RRI`, `PDURATION` | `RRI` needs positive periods and nonzero start. Zero end gives −100%. Opposite signs need a whole reciprocal period count. `PDURATION` needs positive inputs and can return negative durations. |
| `NPER`, `RATE` | `PMT` cash flow/timing. `NPER` gives zero for equal/opposite balances and `#NUM!` for undefined growth. `RATE` picks a root using its guess. Omitted guesses start at 10% with retries, empties/blank cells at zero. Nonpositive periods give `#VALUE!`, undefined or nonconvergent rates `#NUM!`. General `LET` composition needs permission. |

Whole-cell Calc `FV` can use local vertical `IRR` with a live local guess, or
six-operand `RATE`, as its rate. Other operands are local cells or literals.
`SLN`/`SYD` intersect foreign rectangles, rows, columns or whole axes with
`#VALUE!` on a miss before coercion. Matching `INDEX` slices qualify in
`SUMPRODUCT` and paired statistics, including error handlers. Depreciation
broadcasts singleton axes and gives `#VALUE!` beyond shorter axes.
Arithmetic with cells or numeric/error literals crops unequal nonsingleton axes.
Other array consumers need permission. Excel can reject extreme numeric text.

#### Schedules and returns

| Function | Inputs, defaults and errors |
| --- | --- |
| `FVSCHEDULE` | Scalar rates, constant arrays, areas, intersections and `INDEX`. Arrays/ranges skip text, count logicals as 1/0 and give `#VALUE!` for errors. Scalars coerce and propagate errors. Explicit schedules max 1,048,576 cells. Bare names, unreduced computed areas and unions need permission. |
| `IRR` | Areas, named sequences or `INDEX` up to 1,048,576 positions. Skip blanks/text. One-cell names give `#VALUE!`. Guess picks a root within 20 iterations. Nonconvergence gives `#NUM!`, including mapping saved `Err:523` with a warning. |
| `MIRR` | Arithmetic on literal arrays. Zeros/logicals count as periods. Errors propagate. Missing payment sign gives `#VALUE!`. Undefined discounts or fractional powers of negative ratios give `#NUM!`. Conditional/computed worksheet areas need permission. |
| `NPV` | Discounts from period one. Areas read by row and skip blanks/text. Constant arrays read by column. Numbers/logicals (including zero/false) count as periods. Missing scalars give zero, scalar text `#VALUE!`. Named areas and `INDEX` over explicit areas allow 1,048,576 cells. Larger explicit areas or computed intersections need permission. |
| `XNPV` | Equal schedules with two or more pairs. Text/blanks count as zero, logicals 1/0 and rate errors propagate. Invalid schedules/discounts give `#VALUE!`. |
| `XIRR` | Both payment signs. Omitted or empty-text guesses give 10%, blank cells zero. Invalid/nonconvergent schedules give `#VALUE!`. Nested calls need permission. |

`IRR`/`MIRR` read by column. `XNPV`/`XIRR` pair by row, truncate dates and use the
first date with a 365-day year. Multi-sheet areas/unions need permission in
`IRR`/`NPV`/`XNPV`/`XIRR`. Excel needs modern arrays for `IRR`/`XNPV`/`NPV`
(with `HSTACK` for `NPV`), and `REDUCE`/`LAMBDA` for `RATE`/`XIRR`.
Calc recalculates those latter two natively.

### Scalar and text functions

Worksheet `LET` accepts one or two locals bound to `N(cell)`, numeric literals
or arithmetic over earlier locals. A direct `N(cell)` read is required. The body
uses numbers, locals and arithmetic. Other bindings, nesting and array contexts
require loss permission.

#### Text conversion

| Function | Inputs and limits |
| --- | --- |
| `VALUE` | Qualified en-US numbers, currency, percentages, dates and clocks at the default epoch, including the two-digit window and array `MAP`. Excel gives `#NUM!` on nonzero subnormals. Editable text in names/validation, unions and multi-sheet references need permission. |
| `NUMBERVALUE` | Live text/separators use Calc rules for omission, pre-decimal grouping, XML whitespace and trailing percentages. Excel uses a native scalar for whole-cell Calc calls with [qualified localized literal input and separators](#criteria-and-lookup-formulas), text functions for other supported forms. Excel can round to 15 digits, flush subnormals or give `#VALUE!` for large inputs. Negative-zero caches need permission and Excel recalculates them as positive zero. |
| `DATEVALUE`/`TIMEVALUE` | Scalar dates, clocks and date-times with editor-local spellings. `DATEVALUE` needs default epoch and a qualified null year. Its two-digit window applies to short numeric/month-name dates. ISO text keeps explicit years. `TIMEVALUE` needs default date settings. |
| `FIXED`/`DOLLAR` | Precision −15…15 uses floor and defaults to two places. Empty `DOLLAR` precision gives zero. `FIXED` allows grouping. `DOLLAR` uses local currency and an en-US leading minus. Scaling overflow can give `#NUM!`, extreme currency `#VALUE!` in Excel. |

`TEXT` accepts worksheet scalars and literal pictures up to 128 characters,
including qualified choices by `IF`/`IFERROR`/`IFNA`/`CHOOSE`. Other pictures and
arbitrary format text need permission.

| Picture | Supported forms |
| --- | --- |
| Number | Decimals, grouping, scaling, percentages, scientific notation, quoted affixes, sign/zero sections and two-section negative thresholds. |
| Calendar | Default epoch, Gregorian cutover and qualified two-digit year window. `yyyy-mm-dd`, `yyyy/mm/dd`, `dd.mm.yyyy`, `mm/dd/yyyy`, `dd/mm/yyyy`, `mm/dd/yy`, `dd/mm/yy` and isolated `yy`, `yyyy`, `mmm`, `mmmm`, `ddd`, `dddd` or `NNNN`. Names/separators follow the editor. |
| Clock/elapsed | Hours/minutes/seconds. AM/PM needs hours and 1–9 fractional digits need seconds. Standalone elapsed shows signed time, `#FMT` above 4,294,967,295 seconds. A full date can precede a space or quoted/escaped `T`. Elapsed brackets stay visible. Date prefixes and potentially nonnumeric operands need default epoch and qualified two-digit year window. |
| Mixed fractions | One to three `?` positions per side of `# ?/?` or fixed denominator 1–9999 without leading zeros. Calc padding/rounding, `#FMT` at magnitude ≥2³². Live date text uses clock date settings. |

`COM.MICROSOFT.CONCAT`/`COM.MICROSOFT.TEXTJOIN` accept scalars and rectangles.
`CONCAT` reads rows, treats omissions as empty text and accepts over 253 arguments.
`TEXTJOIN` takes a rectangular delimiter, scalar skip-empty flag and up to 252
text arguments. A whole-cell Calc call with literal delimiter and Boolean flag
keeps direct local cells, ordered local ranges and literals live, with logicals
1/0. Other rectangles use native Boolean coercion. Unions, 3-D references and
over-limit multi-field translations need permission.

Whole-cell `IF` testing a direct local cell with `ISBLANK`/`ISERROR`/`ISNA` can
select an eligible join or literal text. `IFERROR`/`IFNA` take an eligible
`TEXTJOIN` primary and eligible join/literal-text fallback. Direct local
fallback cells need permission and keep the native formula because deletion
and reopen can change type. Joins including `CONCATENATE` follow editor coercion
and text limits. Qualified conditional offsets, joins, character-count
reductions and `EXACT` stay live.

`ORG.LIBREOFFICE.REGEX` keeps worksheet text and match positions editable.
Patterns admit literals, set operations, common Unicode properties, groups,
alternatives, quantifiers and anchors. Numbered/named captures and scalar
conditionals selecting authored patterns/replacements qualify.

| Standalone pattern | Occurrence and replacement |
| --- | --- |
| Literal consuming, direct subject and occurrence cells | Optional literal replacement. Check raw occurrence 0–2,147,483,647 before truncation toward zero. |
| Bare `^`, `\A`, `\z`, `$` or `\Z` on a direct subject cell | Live occurrence or `g` flag cell, optional plain literal replacement. First three also allow literal `g` with replacement or a literal second occurrence (unchanged subject on replacement, `#N/A` on extraction). `$`/`\Z` also match before a final terminator, with CRLF as one. |

Outside those anchor cases, later occurrences need a qualified consuming or empty
pattern. Unsupported syntax or excessive nesting, pattern or replacement bounds
need permission. Calc can drop rich-text LF/CRLF on import while retaining
formula-produced breaks.

| Function | Character rules |
| --- | --- |
| `CLEAN` | Remove controls and unassigned Unicode. Blank gives empty text, logical text 1/0. Errors propagate. Unicode assignments/decimal separators follow the editor. |
| `CHAR`/`CODE` | Calc UTF-8. `CHAR` truncates [0, 256) to bytes and maps above 127 to U+FFFD. `CODE` reads the first encoded byte of the leading UTF-16 unit. Empty text/surrogates give zero. |
| `UNICHAR`/`UNICODE` | Keep NUL, noncharacters and isolated surrogates where applicable. `UNICODE` reads first code point, logicals 1/0. A generated sheet keeps normal finite-number leading-digit rounding. Subnormals use the editor decoder. |

Text parsers, regex and qualified character functions can need Microsoft 365
regex, text or arrays. Variable-denominator fraction pictures need Microsoft
365 arrays. Explicit character-function areas/unions need permission. Under
default date settings, `CLEAN`/`UNICHAR` accept worksheet `INDEX` with live
scalar selectors. Zero intersects the caller.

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
recognizes numbers and logicals. Whole-cell `IF` can choose literals, direct
cells, negation or the tested cell times a numeric literal.

Standalone Calc `COUNT` counts numbers/logicals in direct local cells and
ordered local ranges. Separate arguments and `~` members count repeats and
overlaps. Deleting a whole union member resets the count to zero.

| Whole-cell use | Supported composition |
| --- | --- |
| Arithmetic/comparison | Negation or `+`/`-`/`*`/`/` with numeric literal or between two union counts. Compare two local unions or direct count with nonnegative integer through 2⁵³ in either order. |
| `IF` on comparison | One direct-reference or union count permits literals, direct cells or literal errors. Separate arguments/two-union comparisons qualify with text or Boolean literals. |
| `NOT`/`N`/`AND`/`OR` | Negate or convert a two-union comparison to 1/0. `AND`/`OR` take two such comparisons. Their `IF` arms can use matching literal types, text paired with `NA()` or 1/0, or a number paired with direct local `N(cell)`. |

Selected arms supply errors, including `#REF!` from deleted `N(cell)`. Excel
drops deleted separate COUNT arguments immediately. Calc shows `#REF!` until
reopen, then numeric/live arms can display as logical. With permission,
`IFERROR` can wrap separate direct local references with text/signed numeric
fallback. Excel can count surviving arguments where Calc falls back. Overlength
conversions can keep native `COUNT` with permission.

| Function | Conversion and limits |
| --- | --- |
| `XOR` | Odd parity of nonzero numbers/true logicals. Ranges, names and union members skip blanks/text. Direct/array text or no usable operand gives `#VALUE!`. Omissions false. Arithmetic intersects the caller. |
| `TYPE` | Number 1, text 2, logical 4, error 16, array 64. Qualified formulas use evaluated type, with 8 for successful scalar computed-pattern `XLOOKUP` references. Calc can report imported logicals as 8 or repeat array codes in `SUMPRODUCT`. Scalar intersection miss gives `#VALUE!`. Unions/multi-sheet areas need permission. |
| `N`/`T` | `N` maps logicals to 1/0, text/blanks to zero. `T` keeps text, gives empty text for other non-errors. Both propagate errors. Explicit multi-cell areas and reference operators need permission. |
| `ISFORMULA`/`ISREF` | Qualified references/names including error cells. `ISFORMULA` takes a single cell, false for invalid selection. `ISREF` also takes ranges/unions. Default-calendar worksheet `INDEX` allows live scalar positions. `ISFORMULA` intersects at zero. |
| `ERROR.TYPE` | Seven standard errors, otherwise `#N/A`. Whole-cell `SQRT`/`LN`/`LOG10`/`LOG` keep Calc `#N/A` domain errors directly or in one `IFNA` with literal/error fallback. In two-argument `LOG`, a first operand error literal precedes a computed base error. Explicit multi-cell areas, unions and `ORG.OPENOFFICE.ERRORTYPE` need permission. |

Inside `ERROR.TYPE`, math on direct cells/qualified constants can use lazy
[scalar branches](#formulas-and-names). Classified fallbacks need a direct-cell
or constant `CHOOSE` selector or `IFNA` primary. `SWITCH` uses numeric literal
keys and direct-cell/constant selector. `IFS` takes one live direct-cell condition
with direct math arms and optional `TRUE()`.

Saved `[#REF!]` and `#REF!` literals keep errors through handlers. Geometry
queries give Calc `Err:504` or Excel `#VALUE!`. Absent sheets give `#REF!` for
cells and `#NAME?` for ranges. `OFFSET` checks position/size first. `IFERROR`
catches calculated errors and passes a selected absent cell reference through.
A selected absent union operand is catchable. `SUM` allows one `IF` between
single cells in a union, with at most one absent. Scalar comparisons or literal
logical/error conditions qualify. Type tests on a live cell work with two live
arms. Bare-cell conditions with an absent arm need permission for coercion.

| Complete reference argument | Result |
| --- | --- |
| `:` | Outermost live endpoints across sheets and all list endpoints |
| `!` | Nonempty pairs from bracketed references or qualified selectors. Empty gives `#NULL!`. Native 3-D grid intersections need permission. |
| `~` | All areas across sheets, including repeats/overlaps |

`SHEET` indexes current/first referenced sheet or a case-insensitive name.
`SHEETS` counts authored sheets including Calc multi-argument spans with repeats
and overlaps. Both skip generated sheets and follow moves. Invalid types,
missing names or multiple surviving areas give `#VALUE!`. `AREAS` counts a
3-D range as one, gives `#VALUE!` for scalars and needs permission for names.

`CELL`/`AREAS`/`SHEET`/`SHEETS`, fixed `OFFSET` and qualified `INDEX` keep
resolved union errors. Scalar handlers can choose references. Array error
tests and unknown extents need permission. On an absent/failed `OFFSET` anchor,
scalar `IF` positions/sizes can select bounded integers or explicit errors.
`ERROR.TYPE` classifies the result, including one qualified `IFNA`. Raw cell
positions, live fallback cells, classifier arithmetic and live geometry with an
absent endpoint need permission.

`CELL` reads the top-left cell of a single-sheet reference, fixed range name or
qualified selector. Invalid selectors propagate errors.

| Literal property | Result |
| --- | --- |
| `COL`, `ROW`, `SHEET` | Position |
| `ADDRESS` | Absolute A1 with rename-aware qualifiers. |
| `CONTENTS` | Blanks/logicals return numbers. Omitted position is circular and needs permission. |
| `TYPE` | `b` blank, `l` text (including empty), `v` numbers/logicals/errors/self-references/omission. |

With no position, `COL`, `ROW`, `SHEET` and `ADDRESS` use the caller. An explicit
empty position gives `#REF!`. Unsupported properties need permission.

#### Arithmetic and rounding

Live recalculation uses `LET`. Direct transpose dimensions and fixed scalar matrix
calculations can use simpler formulas in names and validation bounds. Scalar-only
functions need permission for unreduced ranges.

| Functions | Rules |
| --- | --- |
| `BITAND`, `BITOR`, `BITXOR`, `BITLSHIFT`, `BITRSHIFT` | Floor scalars. Masks and shift inputs must round to unsigned 48-bit integers. Negative shift counts reverse direction. Wide right shifts clear the value. Left shifts scale by powers of two within editor limits. |
| `COT`, `CSC`, `SEC` | Scalar radians, including reduction near poles. Magnitude >2⁶⁴ gives `#VALUE!`. `COT`/`CSC` give `#NUM!` at zero. |
| `ACOT`, `DEGREES`, `RADIANS`, hyperbolic functions | Scalar editor precision/coercion. `ACOT` returns principal radians. `COTH`/`SECH`/`CSCH` use reciprocals, with numeric errors at zero for `COTH`/`CSCH`. |
| `DELTA`, `GESTEP` | Numeric equality/threshold. Omitted or empty-text second operand gives zero. |
| `EVEN`, `ODD`, `ISEVEN`, `ISODD` | `EVEN`/`ODD` round near integers away from zero, coerce numeric/logical text and take blanks as zero. Predicates take numbers/logicals and error on text or blank references. Scalar errors propagate. Default-calendar worksheet `INDEX` can select cells or calculations over one range, intersecting at zero positions. |
| `QUOTIENT`, `MROUND` | Two scalars, near-integer truncation or Calc decimal midpoint/opposite-sign rules. Blank gives zero. Formula-empty text, overflow and valid division by zero give `#VALUE!`. Valid zero multiples give zero. Calc can reorder imported selector errors. |
| `MOD` | Approximate floor/subtraction preserve divisor sign. Zero divisor gives `#DIV/0!`. Nonfinite/out-of-range gives `#VALUE!`. Blank/empty slots give zero. Worksheet intersection and elementwise `SUMPRODUCT` qualify. |
| `GCD`, `LCM` | Scalars, ranges, unions, names and integer constant arrays. Skip range text/blanks. Scalar omissions give zero, negatives `#VALUE!`. `LCM` divides before multiplication and rounds intermediates at editor precision. |
| `SQRT`, `LN`, `LOG10`, `LOG`, `ASIN`, `ACOS`, `EXP` | Calc scalar coercion/intersection and elementwise `SUMPRODUCT`. Blank and empty literal cells give zero. Formula-empty text, negative roots, nonpositive log arguments and invalid bases give `#VALUE!` outside the [domain error profile](#type-and-reference-tests). `LOG` defaults to base ten, explicit empty arguments give zero. |
| `FACT`, `FACTDOUBLE` | Approximate near-integer scalar. Rounded values above 170 or 300, respectively, give `#VALUE!`. `FACT` rejects negatives. |
| `COMBIN`, `COMBINA`, `PERMUT` | Calc approximate floor and error for oversized selections. `COMBINA(0;0)` gives zero. |
| `PERMUTATIONA` | Approximate floor on both operands. Negative gives `#VALUE!`, zero selections one. `SUMPRODUCT`, paired statistics and qualified matrices broadcast singleton axes and give `#VALUE!` at missing positions. |
| `MULTINOMIAL` | Scalars, rectangles, constant arrays. Calc signed 32-bit coercion on the first operand, separate rounding thereafter. Unions and 3-D ranges need permission. |

Directed rounding uses Calc near-integer approximation and uses operand signs
even if the product underflows.

| Function | Sign and mode |
| --- | --- |
| `CEILING`, `FLOOR` | OpenFormula sign constraint, significance defaults to one. Valid explicit zero returns zero. Mode changes negative rounding direction. |
| `CEILING.MATH`, `FLOOR.MATH` and Microsoft aliases | Ignore significance sign and take mode. |
| `CEILING.PRECISE`, `FLOOR.PRECISE`, `ISO.CEILING` and Microsoft aliases | Absolute significance and mathematical direction. |
| `COM.MICROSOFT.CEILING`, `COM.MICROSOFT.FLOOR` | Legacy two-argument rules allow positive significance for negative inputs. Legacy `FLOOR` with zero significance and nonzero value gives `#VALUE!`. |

`POWER`/`^` keep grouping and Calc scalar coercion. Retained scalar text follows
calculation locale. Eager concatenation and a positive literal outer exponent can
share the binding. Scalar `CHOOSE` with a local selector can choose two to thirty
positive normal literal bases and direct local exponents before coercion.
Zero to zero gives one. Negative bases accept integers and approximate
reciprocals of odd integers. Matrix powers broadcast singleton axes and crop
unequal axes. Odd roots need one matrix operand. Excel gives `#NUM!` when nonzero bases and exponents underflow its normal range.
Editors differ near limits and on subnormals.

`MUNIT` uses Calc scalar coercion and approximate floor. Determinants, inverses
and products take numbers/logicals, with `#VALUE!` for text/blanks. Computed
matrices use worksheet arrays. Names and validation bounds take fixed scalars.
`MDETERM`/`MINVERSE` need square matrices. Computed matrices cannot share a scalar
formula with implicitly intersected ranges/names. Near-singular determinants
vary. `MINVERSE` keeps matrix results for array consumers or fixed ranges.
Zero determinant gives `#VALUE!`. `MMULT` keeps expression errors and positional
cell errors, with `#VALUE!` for incompatible dimensions.

Matrix `PERMUT` uses `PERMUTATIONA` shape and Calc multiplication order in
`SUMPRODUCT` and paired statistics. Overflow gives `#NUM!`. Live products keep
factors, grouping, errors and overlap. Three or more calls also accept `INDEX`
over a rectangle with in-range literal positions.

Selection/reshaping that converts physical blanks to empty text needs permission,
including filter fallbacks. Literal flattening modes can drop blanks. Sorts
with possible text or error keys, physical result blanks or some singleton type
queries need permission. Expansion, flattening and wrapping keep caches for
grid-ending array controls and constructed controls with an implicit intersection
outside arrays. Except `TRANSPOSE`, functions in the table have the `COM.MICROSOFT.`
prefix.

| Function | Selection and result rules |
| --- | --- |
| `TRANSPOSE` | Strict accepts known value-producing operands and direct dimension queries. Neighboring implicit intersections can conflict with array results. |
| `FILTER` | Positive numbers/true select an axis. Text or errors fail. Fallbacks take values/arrays. Whole-cell `COUNT(FILTER(...))`/`SUM(FILTER(...))` allow blanks with distinct fixed, row-aligned local data/mask columns and numeric literal fallback. |
| `SEQUENCE` | Row-major, live scalar dimensions/start/step. Valid omitted/empty slots give one. Dimensions use approximate floor and grid limits, fixed results keep their rectangle. |
| `SORT`/`SORTBY` | Stable ties, live fields or row/column keys. First `SORT` field occurrence governs. Strict accepts qualified numeric/logical fields with companion text for `SORT`, numeric/logical constant keys and qualified type predicates for `SORTBY`. Matrix orders need permission. |
| `UNIQUE` | Live scalar flags select first or only unique rows/columns. Strict accepts qualified number/logical/simple text keys. Physical blanks, locale-sensitive keys and matrix flags need permission. |
| `TAKE`/`DROP` | Positive scalar counts start at beginning, negative at end, omission keeps axis. Live two-cell row counts need permission, a whole-cell Calc 4×3 array over fixed local 4×3 reference plus zero, fixed local two-row counts and column count one. XLSX can exclude inserts between counts. Other multi-cell counts keep caches. |
| `CHOOSEROWS`/`CHOOSECOLS` | Signed scalar or rectangular indexes select, reorder or repeat axes. Matrices read down selector columns. |
| `EXPAND` | Live padding and dimensions, with dimension arrays read per output. Omitted axes keep size. |
| `HSTACK`/`VSTACK` | Append live values/areas. Unequal inputs leave `#N/A` gaps. Reference errors retain position. |
| `TOCOL`/`TOROW` | Live order and ignore flags, including per-output flags. Can drop physical blanks and errors separately or together. Formula-empty text stays. Empty selections give `#N/A`. Unfiltered vector must fit its XLSX axis. |
| `WRAPCOLS`/`WRAPROWS` | Live count/padding, arrays read per output. Count can exceed length. Omitted padding gives `#N/A`, explicit empty gives zero. |
| `TEXTBEFORE`/`TEXTAFTER` | Live delimiters use column order for ties. Negative instances count backward through forward matches. Case, end matching and fallback stay live. Other operands are scalar. |
| `TEXTSPLIT` | Split rows then columns. Live delimiter rectangles use column order for ties. Scalar text, modes and padding. Uneven rows take supplied text padding or `#N/A`. Intermediate arrays/formulas must fit XLSX limits. |

#### Product sums and subtotals

`SUMPRODUCT` evaluates each operand once and sums matching-position products.
Unequal dimensions give `#VALUE!`. Logicals count as 1/0, blanks/text as zero,
errors propagate even beside zero. Depreciation slices skip text positions and
their partner errors. Arithmetic/comparisons broadcast scalars. Rectangular
constants need formula/argument headroom. Calc can reject wide compound formulas
with multiple generated scopes. A literal in an outer `SUMPRODUCT` can keep a
wide call in literal addition or a scalar `IF` true arm with numeric literal or
qualified error alternative.

`SUBTOTAL` accepts literal codes 1–11 and 101–111, which take explicit same-sheet ranges and skip mapped
filter hides and nested subtotals. Codes 101–111 also skip manual hides. XLSX can
lose the distinction for 1–11. Manual hides inside AutoFilter or filter hides
outside it keep the saved value with permission.

`COM.MICROSOFT.AGGREGATE` takes literal codes/options over one ordered local
rectangle in explicit range syntax, including identical endpoints. COUNT (2),
COUNTA (3), SUM (9) allow options 0–7. Excel reduces in column order and counts
logicals as 1/0 for numeric reductions. Single-cell `INDEX` ranges keep visibility
and nested exclusions. Manual hides within a filter can affect Excel's upstream
`SUBTOTAL`.

The complete option-6 scalar forms include hidden/nested entries, count logicals
as 1/0 and skip errors, up to 1,048,576 positions. Excel can flush subnormals.
Growth beyond the limit gives `#VALUE!` unless specified.

| Code | Result and inputs |
| --- | --- |
| AVERAGE (1) | Column-order compensation and Calc final cancellation. Empty gives `#DIV/0!`. |
| MAX (4), MIN (5) | Empty gives zero. |
| STDEV (7), STDEVP (8), VAR (10), VARP (11) | Compensated mean, approximate subtraction before squaring. Sample needs two values, population one, otherwise `#DIV/0!`. Excel keeps normal results from subnormal squares. Beyond the limit Calc still reduces, Excel gives `#NUM!` when enough values qualify. Full deletion retains `#REF!` after reopen. |
| MEDIAN (12), MODE (13) | Median averages two centers for even samples, mode takes smallest tie. Empty median or no repeated mode gives `#VALUE!`. Full mode-range deletion retains `#REF!` after reopen. |
| LARGE (14), SMALL (15) | Direct local rank, propagated errors. Invalid/empty rank gives `#VALUE!`. Calc applies integer approximation, then rounds positive LARGE ranks up and SMALL down. |
| QUARTILE.INC (17) | Literal integer 0–4, direct local selector or cell plus zero. Live selectors use approximate floor. Empty sample gives `#VALUE!`. |
| QUARTILE.EXC (19) | Live literals, direct cells, `cell+0` or `IF(ISBLANK(cell), number, cell)`. Approximate floor before 1–3 check. Selector errors precede deleted samples. |
| PERCENTILE.INC (16), PERCENTILE.EXC (18) | Live scalars including arithmetic and blank conditionals. Selector errors precede range reads. INC includes 0 and 1. EXC requires an interior percentile and in-sample rank. One position only accepts 0.5. |

Quartile 2 gives the median. Other quartiles/percentiles interpolate adjacent
ranks. With a saved `[#REF!]` sample, either percentile and QUARTILE.EXC take a
direct local cell, numeric literal or `NA()`. QUARTILE.EXC also takes cell plus
zero. Invalid numeric selectors give an argument error. QUARTILE.INC otherwise reports
the broken reference. After live deletion, XLSX can keep a selector error where
ODS reopen gives a reference error. Other codes, bare/computed data, multi-area
inputs, defined expressions, validation and authored arrays need permission.

### Statistical formulas

`FREQUENCY` takes fixed rectangles and bracketed lists with repeats or cross-sheet
areas. Inclusive column bins preserve order plus an overflow count. The first
duplicate receives boundary counts, empty bins return one count. References skip
blanks/text, count logicals as 1/0 and prioritize bin errors. Oversized lists,
standalone horizontal bins, 3-D areas, computed list members, defined expressions
and validation need permission.

Calc approximate floor applies to chi-square/t/F degrees of freedom and
Poisson/binomial/negative binomial/hypergeometric counts. Excel can differ at
large counts or give `#NUM!`. Chi-square/F quantiles retain extreme tails, taking
[0, 1) on the left or (0, 1] on the right, with zero at the included endpoint.
`NORMDIST`/`POISSON`/`EXPONDIST`/`BETADIST`/`GAMMADIST`/`CHISQDIST` default to
cumulative. Empty flag gives density/mass in the first four. Dotted modern names
below use `COM.MICROSOFT.` except `BINOM.DIST.RANGE`.

| Family | Functions, domains and limits |
| --- | --- |
| Normal | `NORMDIST`/`NORMINV`/`STANDARDIZE`, `LEGACY.NORMSDIST`/`LEGACY.NORMSINV`, `NORM.DIST`/`NORM.INV`/`NORM.S.DIST`/`NORM.S.INV` cover density, cumulative, quantile and standard scores. Very large finite inputs give zero density for `PHI` and signed half-probabilities for `GAUSS`. |
| Lognormal | `LOGNORMDIST`/`LOGINV` and `LOGNORM.DIST`/`LOGNORM.INV` default mean 0, deviation 1. Empty deviation gives zero. Nonpositive inputs give cumulative zero or density `#NUM!`. Inverse probability (0, 1). |
| Counts | `POISSON`/`POISSON.DIST` need nonnegative count/positive mean. `BINOMDIST`/`BINOM.DIST` take successes [0, trials] and probability [0, 1]. `BINOM.DIST.RANGE` gives mass over one count or inclusive interval, with empty upper bound zero. Calc can fail to import it. `CRITBINOM`/`BINOM.INV` choose the first count meeting the threshold. Zero trials or probability give zero. Other endpoints give trials. |
| Other counts | Legacy `NEGBINOMDIST` permits signed counts summing above one. Four-argument `NEGBINOM.DIST` needs nonnegative failures/positive successes. Excel can retain small probabilities Calc rounds to zero. `HYPGEOMDIST`/`HYPGEOM.DIST` take a fifth cumulative flag (optional for legacy), zero mass for valid impossible outcomes. Large-population fallback covers groups/complements up to 512. Calc array `MAP` can give `#NAME?`. |
| Weibull, exponential | `WEIBULL`/`WEIBULL.DIST` need input ≥0 and positive shape/scale. At zero, density is `1/scale` for shape 1, zero above 1 and `#NUM!` below 1. `EXPONDIST`/`EXPON.DIST` need positive rate, with zero at negatives. |
| Gamma | `GAMMA` takes positives/negative nonintegers. `GAMMALN`/`GAMMALN.PRECISE` require positives. `GAMMADIST`/`GAMMA.DIST` need positive shape/scale. Negative input gives zero in OpenFormula or `#NUM!` in Microsoft. At zero, density with shape <1 gives `#DIV/0!`. `GAMMAINV`/`GAMMA.INV` need positive shape/scale (otherwise `#NUM!`) and probability [0, 1). Normal approximation starts at shape 8,192. |
| Error/correlation transforms | `ERF`/`ERFC`/`ERF.PRECISE`/`ERFC.PRECISE` keep narrow intervals and same-sign tails. Second `ERF` operand gives a signed endpoint, empty/omitted uses one-argument behavior. `FISHER` on (−1, 1) and finite `FISHERINV` are pointwise in authored arrays. |
| Chi-square | `CHISQDIST`/`CHISQ.DIST` give left tail or density, zero at origin. Negatives give zero in OpenFormula and `#NUM!` in Microsoft, which caps degrees at 10¹⁰. `LEGACY.CHIDIST`/`CHISQ.DIST.RT` give right tails. Legacy gives one on nonpositive inputs, Microsoft `#NUM!` on negatives. `CHISQINV`/`LEGACY.CHIINV`/`CHISQ.INV`/`CHISQ.INV.RT` use a normal-quantile expansion from 16,384 degrees. |
| Student’s t | `LEGACY.TDIST`/`T.DIST`/`T.DIST.RT`/`T.DIST.2T` give density/tails. Modern left/right forms take signed inputs, legacy/two-tail need nonnegative. `TINV`/`T.INV`/`T.INV.2T` take probability (0, 1), with zero at one for two-tailed inverses. |
| F | `FDIST`/`LEGACY.FDIST`/`F.DIST`/`F.DIST.RT`/`FINV`/`LEGACY.FINV`/`F.INV`/`F.INV.RT` use floored degrees in [1, 10¹⁰). Omitted/empty selector gives cumulative. Negatives give zero for `FDIST`, `#NUM!` otherwise. Pointwise tails need qualified worksheet arrays. |
| Beta | Positive shapes and increasing bounds, default [0, 1]. `BETADIST` zeros density and caps cumulative outside bounds. `BETA.DIST` gives `#NUM!`. `BETAINV`/`BETA.INV` take [0, 1] and return authored bounds at endpoints. |
| Confidence margins | `CONFIDENCE`/`CONFIDENCE.NORM`/`CONFIDENCE.T` need alpha (0, 1), positive deviation and floored size ≥1. t at size one gives `#DIV/0!`. |

Excel numeric aggregates generally skip referenced blanks/text/logicals, coerce
direct logicals/numeric text and propagate errors. A-functions skip blanks,
count text as zero and logicals as 1/0. Direct areas/unions as scalar selectors
need permission. Sample functions accept qualified ranges, rectangular constants
and separate sample areas. `MODE`/`PERCENTRANK`/`GEOMEAN`/`HARMEAN` need permission
for 3-D samples and embedded unions. Caches survive. Recalculation can differ
for referenced logicals, scalar numeric text, empty samples, invalid ranks,
large midpoints and zero spread.

| Functions | Sample and selector rules |
| --- | --- |
| `MEDIAN`/`SMALL`/`LARGE` | `MEDIAN` needs a nonempty argument. `SMALL`/`LARGE` need a sample and scalar rank, possibly a qualified reduction. `SMALL` floors, `LARGE` rounds away from zero. Empty numeric samples/invalid ranks give Excel `#NUM!`. Calc can give `#VALUE!` for invalid ranks. |
| `MODE` | Range/name/array/union text and blanks skipped. Logicals 1/0, omissions zero. Direct text gives `#VALUE!`. Live `MODE.MULT` reduction takes smallest tie, `#N/A` if no repeats. |
| `COM.MICROSOFT.MODE.SNGL`/`COM.MICROSOFT.MODE.MULT` | One explicit local column including relative singleton range. SNGL keeps one-cell array alone, plus a numeric literal or in `IFERROR` with finite numeric fallback. MULT keeps a bounded vertical authored array. Ties follow first occurrence. One mode fills the block, unused rows after several show `#N/A`. First sample error propagates and no repeats gives `#VALUE!`. |
| Percentiles, quartiles and ranks | `PERCENTILE`/`PERCENTILE.INC`/`PERCENTILE.EXC` and `QUARTILE`/`QUARTILE.INC`/`QUARTILE.EXC` use scalar selectors, with quartile floor. `RANK`/`RANK.EQ`/`RANK.AVG` default descending. AVG averages ties. `PERCENTRANK`/`PERCENTRANK.INC`/`PERCENTRANK.EXC` interpolate distinct neighbors, use first exact tie and return 1 for matching singleton. Precision defaults to three significant digits, otherwise floor and require ≥1. |
| `GEOMEAN`/`HARMEAN`/`TRIMMEAN` | Means need numbers, check errors before domain, reject direct text. Geometric accepts zero, harmonic needs positive samples. `TRIMMEAN` validates [0, 1) before trimming equally, including contiguous sheet spans. Oversized stacks and 3-D union members need permission. |
| Deviations and spread | `STDEV`/`VAR` use n−1 for ≥2 numbers. `STDEVP`/`VARP` use n for ≥1, zero for singleton. `AVEDEV`/`DEVSQ` use population coercion and give zero for singleton. `STDEVA`/`STDEVPA`/`VARA`/`VARPA`/`AVERAGEA`/`MINA`/`MAXA` use A-function coercion. |
| `SKEW`/`SKEWP`/`KURT` | Skewness needs ≥3, kurtosis ≥4 numbers. `SKEWP` maps to `SKEW.P`. Excel gives `#DIV/0!` for too few values or zero spread. |

Paired statistics and t/F/chi-square tests need permission for explicit unions
and sheet spans. Regression/correlation shape mismatch usually gives `#N/A`,
depreciation slices and `SUMX` give `#VALUE!`. `SUMX` takes rectangular constants.
Depreciation slices, `SUMX2MY2` and `SUMX2PY2` skip blank/text pairs and count
logicals as 1/0. `SUMXMY2` uses editor numeric-text coercion.

| Functions | Sample and error rules |
| --- | --- |
| `CORREL`/`PEARSON`/`COVAR`/`SLOPE`/`INTERCEPT`/`RSQ`/`FORECAST`/`STEYX` | Matching dimensions. `FORECAST` needs scalar prediction. Live depreciation slices give `#VALUE!` for empty samples or fewer than three `STEYX` pairs. |
| `PROB` | With permission, complete Calc worksheet calls take equal-height explicit local columns and inclusive local-cell or literal bounds. Reversed bounds sort, omission of upper means exact. Invalid entries map `Err:502` to `#VALUE!`. Near-limit sums vary by editor. |
| `TREND`/`GROWTH` | With permission, one scalar prediction over matching local columns or authored array over direct local ranges. One predictor accepts either axis, defaults to `1..n`. Multiple predictors need matching training/prediction dimensions up to 64. Omitted predictions reuse training data. Intercept is omitted or literal logical. Singular fits, logical/error inputs and deletions vary. Excel keeps `#REF!` after deletion, Calc can reopen with `Err:502` or `Err:504`. |
| `LINEST`/`LOGEST` | With permission, authored coefficient row or exact five-row statistics block with `TRUE()`. Up to 64 reverse-order coefficients, then constant. Direct local response/predictors match observations. Omitted/empty predictor uses `1..n`. Intercept defaults to `TRUE()`. Fit/deletion errors vary. |
| `TTEST`/`T.TEST` and `FTEST`/`F.TEST` | T allows paired, pooled or Welch with approximate floor selectors. Paired ranges skip missing members and partner errors. F reads independent rectangles, needs ≥2 values with positive variance in each or `#VALUE!`. Variance overflow gives `#NUM!`. |
| `LEGACY.CHITEST`/`CHISQ.TEST` | Right tail over matching actual/expected rectangles, degrees from shape. Skip blank pairs, logicals 1/0. Text gives `#VALUE!`, zero expected `#DIV/0!`. Finite statistics yield zero on probability underflow. |
| `ZTEST`/`Z.TEST` | Upper tail for ≥2 numbers, counting every union occurrence. Omitted deviation uses positive sample estimate. Empty/nonpositive deviation gives `#VALUE!`. Direct/absolute named spans follow sheet changes. Excel needs three-dimensional `HSTACK`. |

T, F and Z skip text/blanks and count logicals as 1/0. Z retains small upper
tails and wide-value cancellation remainders. Excel flushes subnormal worksheet
values to zero. Array and formula limits can affect rounding.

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
`TRUE`/`FALSE`. Numeric text, formatted values and Unicode folding vary by editor.

| ODF mode | Criteria and keys |
| --- | --- |
| Regex | Escaped punctuation is literal. Criteria operators need permission. Lookups skip blanks and need Microsoft 365 and authored patterns or choices. Unsupported ICU and arbitrary editable patterns need permission. |
| Literal | Literal punctuation. |
| Wildcard | Editable `*`, `?`, `~*`, `~?` and `~~`. Active criteria need Microsoft 365 or equivalent `REGEXTEST`. |

Direct criteria ranges accept numeric/logical literals, numeric comparisons, empty
strings and whole-cell text equality or inequality. Names and validation helpers
need fixed sheets and axes. `SUMIF`/`AVERAGEIF` use the criteria area when values
are omitted. An explicit reference projects that shape from its top-left and clips
to the grid. Bounded
literal `COUNTIF` on a direct local area gives zero on no match and `#REF!` on deletion.

`COUNTIFS`, `SUMIFS`, `AVERAGEIFS`, `COM.MICROSOFT.MINIFS` and
`COM.MICROSOFT.MAXIFS` accept up to 127 equal-shaped pairs. Literal averages/extrema
and live Calc value reductions skip blanks/text and propagate selected errors.
Extrema and live reductions count logicals as 1/0. Literal averages skip them in
Excel and can count them in Calc. Empty sums/extrema give zero, empty averages
`#DIV/0!`.

**Live numeric thresholds**

Bare `N(cell)` matches numeric/logical keys. Ordered forms join `"<"`, `"<="`, `">"`
or `">="` to `N(cell)`. Blank/text thresholds become zero. Calc rendered precision
makes comparisons approximate outside exact integers below 2⁵³. Excel can flush
subnormals. Standalone bare Calc `COUNTIF` accepts a direct multi-cell area and
foreign area or threshold, skips blank/text/error keys and checks threshold errors
first. `"="&N(cell)` can also match text using the editor decimal separator, with
permission in a direct local area. This accepts exact integers below 2⁵³ in magnitude
or binary representations of hundredths below 10¹². Other values give `#N/A`.

These profiles need permission. Direct areas occupy one sheet, local references
are unqualified, and aligned ranges have equal shape.

| Criterion | Eligible functions and operands |
| --- | --- |
| Bare or ordered with projected values | `SUMIF`/`AVERAGEIF` accept a direct area with optional direct value anchor/range. Bare areas are local. Ordered areas and direct threshold cells can be foreign. |
| Ordered count | `COUNTIF` uses a direct row, column or rectangle of 2–1,048,576 positions. Area or threshold can be foreign. Threshold errors precede deleted-area `#REF!`. |
| One ordered | `SUMIFS`/`AVERAGEIFS`/`MINIFS`/`MAXIFS` over equal-height direct local columns. |
| Two ordered | All five multiple-criteria functions with aligned direct local multi-cell areas. Standalone value reductions also take foreign areas and thresholds. `COUNTIFS` takes foreign areas with at least one foreign threshold. |
| Three ordered, or one/two ordered plus a numeric literal | All five with aligned direct multi-cell areas and thresholds on any sheet. Literal in any position. |
| Ordered singletons | Two or three ordered thresholds using explicit identical relative endpoints on local one-cell ranges. Two ordered `COUNTIFS`/`MINIFS`/`MAXIFS` also accept foreign one-cell ranges. |
| Two bare or bare plus ordered | All five standalone Calc functions with aligned direct local multi-cell areas and thresholds on any sheet. Mixed order also takes foreign areas. Two bare thresholds allow foreign `COUNTIFS` criteria areas or a foreign `SUMIFS`/`AVERAGEIFS` value area with local criteria. |

**Partial-cell tests**

All five accept one blank/occupied test plus one or two ordered thresholds over
bounded direct multi-cell areas. `""` and `"="` match physical blanks. `"<>"`, all-star
wildcards and `(?s).*` match occupied cells, including formula-empty text.

Single-cell matrices accept case-sensitive regex substrings such as `(?-i:cat)` over
`IF(ISTEXT(range);range;"")` with identical references and bounded direct areas.
`COUNTIF` takes the test alone, and all five take it with up to two ordered
thresholds. Bodies contain 1–32 ASCII letters, digits, spaces, hyphens or
underscores. `^`/`\A` and `\z` qualify inside or around the case-sensitive group.
Terminal `$` keeps caches because Calc can match before a final line break.
Wildcard substrings between stars need an ASCII digit and at most 32 decoded
characters, with escaped wildcards, spaces, hyphens or underscores. Other
partial-cell tests keep caches.

Different one-cell projection anchors can resize on copy. One-cell projections
allow bare or explicit singleton companions. Multi-cell projections need
multi-cell companions. For a bare blank/nontext projection, Calc gives an
invalid-range error and Excel `#VALUE!` unless a later threshold errors. If a
later range is deleted, Calc can report a reference error where Excel gives
`#VALUE!`. Formula-empty text counts as text. Unequal ranges recover on alignment.

**Quoted and parsed numeric criteria**

With one or two ordered thresholds, quoted integers and percentages accept a sign,
leading zeros and up to 15 ASCII digits. Percentages end in `%`. Numbers and
logicals compare numerically, text by authored spelling. Other forms keep caches.

With permission, literal `NUMBERVALUE` stays live in standalone
`COUNTIF`/`SUMIF`/`AVERAGEIF` over bounded direct areas. Signed decimals use up to
15 ASCII digits, distinct literal `.` and `,` separators, and groups of three
after 1–3 digits. Localized grouping adds ordinary, no-break or narrow no-break
spaces, straight/curly apostrophes, or Arabic thousands punctuation with Arabic
decimal. A deleted value anchor can stay shifted until Calc reopens (`Err:504`).
Excel gives `#REF!`.

Live Calc `NUMBERVALUE(T(cell))` needs permission and uses ASCII digits with Arabic punctuation.

| Decimal separator | Grouping separators |
| --- | --- |
| Comma | **Period**, **ordinary space**, **no-break space**, narrow no-break space |
| Dot | Comma, **ordinary space**, **straight or curly apostrophe**, **Arabic thousands punctuation** |
| Arabic decimal | **Ordinary space**, **Arabic thousands punctuation** |

`COUNTIFS` accepts the parsed key anywhere with one to three ordered thresholds.
The four value reductions take one or two thresholds and a separate value range.
Ranges can be foreign and must start aligned and bounded. With Arabic decimal and
ordinary space grouping, they also accept three thresholds over aligned, bounded
local rectangles with at least two rows and two columns. At that arity, foreign
or unequal ranges and row or column vectors keep their caches. Only numeric and
logical keys match. Bold grouping choices qualify for shorter-count profiles. Value reductions,
three-threshold counts, qualified linear counts and shorter qualified counts leave room
below 8,192 characters for saving and sheet renames. See [text conversion](#text-conversion)
for precision.

Live reductions propagate the first selected error in column order. Sums and
averages limit accumulated rounding. Reductions check threshold errors in reverse
before missing ranges. Parsed criteria check the last threshold first. With three
ordered criteria, unequal final ranges precede the first threshold error. Unequal
ranges give Excel `#VALUE!` and can give Calc `Err:502`. Excel also gives `#VALUE!`
beyond 1,048,576 positions. Qualified numeric or quoted literals with one or two
ordered thresholds recover from initially unequal areas on alignment. Calc can reopen
deletions as `Err:504` or `Err:517` where Excel gives `#REF!`. Partial row deletions
can resize differently.

With permission, whole-cell wildcard `COUNTIF`/`SUMIF` take a live local criterion
and bounded aligned local areas. Deletion gives `#REF!`. Other dynamic criteria,
unqualified tildes, ordered text, 3-D ranges and locale-dependent coercion need
permission.

**Database functions**

`DSUM`, `DCOUNT`, `DCOUNTA`, `DAVERAGE`, `DMIN`, `DMAX`, `DPRODUCT`, `DGET`, `DVAR`,
`DVARP`, `DSTDEV` and `DSTDEVP` accept live database/criteria rectangles in literal
or wildcard mode, with field index or header. Up to 16,384 conditions AND within
rows and OR across populated rows, including inserts. Headers or empty conditions
alone match all. Regex needs permission.

Fixed workbook and local names, aliases, database names and qualified `OFFSET`,
`IF`, `CHOOSE` and `INDEX` can select ranges. `INDEX` takes scalar positions on one
sheet. Names can read very hidden sheets. Caller-relative selectors accept
qualified normal/lognormal distributions, `EXPONDIST`, `WEIBULL`, `PHI`, `GAUSS`,
`ERF`, `ERFC`, `STANDARDIZE`, `MOD`, `POWER`/`^`, `SQRT`, `LN`, `LOG10`, `LOG`,
`ASIN`, `ACOS` and `EXP`. Scalar `IF` accepts numeric comparisons and case-sensitive
cell equality/inequality. Logic and `IFNA` compose qualified predicates.
Out-of-grid positions give reference errors.

| Function | Sample and results |
| --- | --- |
| Numeric reductions | Numbers, logicals as 1/0 and selected errors. Empty numeric samples give `#DIV/0!` for averages, variances and deviations, zero for sums, products and extrema. Sample variance/deviation need two values. |
| `DCOUNT`, `DCOUNTA` | Omitted, rounded-zero index or identical database rectangle counts matches. Other multi-cell named fields give an argument error. `DCOUNTA` counts formula-empty text. |
| `DGET` | One field including named text, logicals and errors. No match or selected physical blank gives `#VALUE!`. Multiple matches give `#NUM!`. |

Recalculation needs modern arrays. Calc can lose empty text or LF on import,
changing matches.

**Lookups**

Bounded areas accept absolute names, qualified local names and local shadowing.
Numbers and logicals share a match class. Exact text keys can use literals,
references and simple number/Boolean strings.

| Lookup | Operands and behavior |
| --- | --- |
| Exact `MATCH`/`VLOOKUP`/`HLOOKUP` | Final slot `0`, `FALSE()` or empty. Edited `MATCH` needs a row, column or cell. Literal/wildcard modes allow scalar keys and fixed singleton names. Text searches nonblank entered text, including numbers/errors. |
| Legacy sorted | Numeric ranges accept numeric/logical keys, scalar modes and singleton names, including numeric/Boolean text in qualified expressions. `MATCH` truncates mode (1/default ascending, −1 descending). `VLOOKUP`/`HLOOKUP` ascend for true, nonzero numeric literals or default. Result indexes floor scalars. Multi-cell indexes need permission. |
| `LOOKUP` | Ascending first column of square/tall tables or first row of wide tables, with numeric/logical key. Omitted values return the opposite edge. Empty third argument gives zero. Explicit vectors can extend within the sheet, and named vectors follow edits. Direct text in `SUM` gives `#VALUE!`. |
| `COM.MICROSOFT.XMATCH`/`COM.MICROSOFT.XLOOKUP` | Scalar keys, bounded vectors and fixed singleton key/fallback names. Exact, nearest, wildcard or regex either way. Sorted binary exact/nearest. Blank key searches empty text, omitted XLOOKUP key searches blanks. Error key cells use zero to choose the key error or fallback. |
| Live first/last exact | With permission, complete Calc `XMATCH`/`XLOOKUP` take `IF(local cell,1,-1)` or its reverse, direct local key/fallback and aligned local vectors. Mode errors precede reference/key errors. Excel gives `#REF!` for deletions and `#VALUE!` for invalid direction or unequal ranges. Calc can give `Err:509` after removal and `Err:504` after reopen. |
| `XLOOKUP` arrays | Authored results follow the search axis, vertical for singletons. Multi-value results convert logicals to numbers. Numeric reduction keys can repeat. |

Nearest linear matching uses key class and can select a later physical blank.
Binary search skips blanks and uses editor collation. Calc can miss keys or
exceed bounds in horizontal binary search. Unmapped computed keys use native
matching. `VLOOKUP`/`HLOOKUP` return logicals as numbers. Selected blanks can show as
empty text, with type and arithmetic distinctions. Calc-locale sorted legacy text,
whole axes, 3-D areas, named lookup definitions and single-cell or cross-sheet-edge
`LOOKUP` extensions need permission.

**Text positions**

`LEN`, `LEFT`, `RIGHT`, `MID`, `REPLACE`, `FIND` and `SEARCH` request Excel
Compatibility Version 2 to count supplementary characters once. Older Excel can
count them twice.

| Function | Live profiles and limits |
| --- | --- |
| `SEARCH` | Literal mode escapes editable wildcards, wildcard mode uses criteria tokens, and regex takes literals or complete `\Q…\E` quotations. Other regex needs permission. Direct literal/wildcard calls check start, subject, then needle. Start accepts logical text. |
| Direct-cell `SEARCH` | UTF-16 starts return character positions after Calc resave. An intact supplementary pair is one wildcard character, with one matchable unit at an interior start. Excel needs modern arrays and `REGEXTEST`/`REGEXREPLACE`/`REGEXEXTRACT` for supplementary wildcards. Whole-cell `IFERROR`/`ISNUMBER` can wrap the call with a live cell or nonempty literal needle. `IFERROR` needs a numeric literal fallback. Excel can miss multi-character folds. Calc can differ around imported LF. |
| `FIND` | One-based case-sensitive, including pointwise authored arrays. Empty needle gives `#VALUE!`, logical text becomes 1/0. UTF-16 starts return character positions. Literal starts truncate to 1–32,767. Omission or truncation to one keeps supplementary positions after compatibility flag loss. Whole-cell `IFERROR` needs two direct cells, omitted or direct-cell start, and a numeric literal fallback. |

Native `SEARCH` handles empty or BMP-only subjects, patterns beyond 4,679 Excel
`LEN` units and generated calls over formula size or nesting limits. Wrappers
must also fit those limits.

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

Groups with positive extents keep hierarchy, order, geometry and metadata under sheet,
fixed-cell or resizing-cell anchors. Empty/collapsed groups, effects and separate
child anchors need permission.

`drawooo:display="none"` needs permission for editable hidden fixed top-level groups,
direct rectangular members and fixed ungrouped rectangles. Showing a group leaves hidden members hidden. Calc can lose nonprinting after
ungrouped rectangle visibility edits. Screen-only and printer-only shapes need permission.

**Geometry and paint**

| Profile | Support and limits |
| --- | --- |
| Rectangles, circles, ellipses, lines | Plain/circular corners, editable center/radius or bounds rounded to EMUs, zero size and negative positions. Picture anchors/repeats apply. Solid RGB with opacity/width or no paint. Unqualified default paint and elliptical corners need permission. Calc can render Excel corner guides differently. |
| Fixed unlabeled Calc shapes | Sheet-anchored diamonds, right triangles and upright centered isosceles triangles retain contours, text areas and connection sites. Right triangles allow both flips, with possible Calc loss of vertical flips above/left of the sheet. Custom contours, adjustments, labels, connector attachments and other mirroring are unsupported. |
| Rotation | Fixed unlabeled LTR rectangles or full noncircular ellipses rotate then translate. Up to 45° counterclockwise or below 45° clockwise. Other angles/skew need permission. Calc can drop rotated shapes moved above the sheet on resave. |
| Gradients | Fixed plain rectangles and full fixed unlabeled ellipses keep two-color linear gradients with permission and matching drawing/insertion paint. A whole-percent rectangle fill border below 100% sets the first stop. Losing independent borders, named palettes or reusable insertion paint warns. |
| Open arcs, chords, sectors | Degrees, grads or radians. Equal angles give zero sweep. Missing angles omit shape/label with permission. Collapsed bounds or distinct ends collapsing at 1/60000° fail with `UnsupportedInput`. Guides survive unequal resizing. |
| Polygons, polylines, paths | Editable view-box scaling, absolute/relative moves, lines, cubics, quadratics, reflection and closure. Unrepresentable precision fails. Standalone absolute untransformed paths allow one or two axis-aligned elliptical arcs with positive radii between cardinal points. Require one contour, tight view box and explicit no fill if open. Moves/resizes keep sweeps and following lines. Calc keeps qualified two-arc tail-point/radius edits. |
| Regular polygons and stars | Corner count, concavity and signed sharpness on a 2^30-unit axis grid. Inherited round/bevel/miter joins and butt/round/square caps. Miter limit 4, viewport dimensions ≤2,147,483,647. Degeneracy, deprecated/unspecified joins and omitted zero-view-box paths need permission. |

Unsupported paths include other elliptical arcs, mixed open/closed filled paths,
empty paths and path groups.

**Labels and text boxes**

Labels keep style, script fonts, spaces, tabs, breaks, alignment and insets. Text boxes
use shape anchors, paint, shadows and fixed dimensions or cell endpoints. Opaque fixed
ungrouped rectangles preserve fill-dependent text color with permission. Explicit RGB stays
fixed. Calc can fix automatic color on resave.

| Setting | Editable profile | Requires loss permission |
| --- | --- | --- |
| Wrapping | `fo:wrap-option` inherits/resets even when empty. Graphic/paragraph `style:punctuation-wrap` includes empty insertion. Calc can drop wrapping on save. | |
| Flow | Horizontal LTR/RTL, Asian vertical (`tb-rl`/`tb`, `tb-lr`) and sideways. Start/end follow paragraphs, `page` follows shape/anchor. Uniform vertical paragraphs orient the body. Calc can misrender Mongolian or lose horizontal column direction. | Mixed and editing-time automatic directions. Unsupported flow elsewhere is diagnosed. |
| Tabs | Up to 32 inherited/reset left/center/right stops. Fixed sheet-anchored boxes keep positive physical intervals on direct Calc automatic paragraphs, including explicit intervals on two paragraphs. Editors can differ after the last stop. | Character alignment, leaders and other intervals. |
| Language | Latin, East Asian and complex languages inherit with span overrides. Empty insertion keeps one. | Conflicting insertion languages. |
| Spacing and kerning | Font metrics set automatic height. Horizontal LTR boxes keep direct fixed spacing to 0.01 pt, whole percentages and normal resets. Excel applies explicit kerning/resets, which Calc can ignore on import. | Minimum, additive and font-independent spacing. |
| Letter spacing | Physical spacing and `normal` on direct spans/plain paragraphs with exclusive automatic label styles in dimensioned ungrouped sheet anchors. | Other tracking, drawing/insertion styles and automatic inter-script spacing. |
| Paragraph geometry | Fixed ungrouped horizontal LTR boxes with exclusive direct automatic styles keep physical left margins separate from insets, first-line/hanging indents inside the body with positive left margins, and 0.01 pt before/after spacing. Calc uses the larger adjoining margin. | Positive right margins and first-line indents at zero left margin can disappear on resave. |
| Box height | With permission, fixed-width ungrouped sheet-anchored boxes with one wrapping LTR paragraph and no size bounds keep automatic height and can shrink below the saved minimum. Other growth keeps saved size. Calc can lose box flags and empty insertion defaults. | Linked boxes, nested lists or tables, and size constraints. |
| Decorative boxes | Fixed ordinary boxes with an exclusive automatic graphic style. False keeps titles/descriptions. Excel clears alternatives when marked decorative. | True with alternatives. |

Punctuation wrapping and languages in cells, notes and print stories need permission.
Solid single/double underlines keep fixed paint and local text-color resets. Bold single qualifies in these profiles.

- Ungrouped boxes with exclusive direct automatic spans and color selectors.
- Fixed ordinary boxes with matching graphic/insertion automatic styles, including paragraph overrides.
- Fixed plain labels with named graphic styles, fixed RGB or text-following paint, and one exclusive automatic child.

Untyped color selectors give one line on direct automatic spans/paragraphs and child graphic
styles. Other inherited double-line overrides can need permission. Other automatic text color
becomes fixed with a warning. Links and unsupported layout/paint need permission.

**Connectors and shadows**

- **Routes.** Straight, 2–5 orthogonal segments or 1–4 open cubics matching a preset
  within 0.01 mm at bends and 0.02 mm per control axis. Ordinary same-sheet rectangles
  attach at matching side midpoints. Unresolved attachments keep saved routes.
  With permission, other open cubics become editable freeforms without routing or
  attachments. Other routes are omitted with warnings. Excel can recompute bends.
  Calc can drop links or drawings.
- **Shadows.** Shapes, pictures and notes inherit visibility, RGB, opacity and signed
  physical offsets. Visible shadows need color and both offsets. Hidden shadows omit
  inactive parameters. EMUs and 1/60000° are native. Resizing keeps physical offsets.
  Blur is unsupported.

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

Whole-number, decimal, DATE, TIME and text-length rules support six comparisons and
inclusive `between`/`notBetween`, including blank, repeated and covered cells. Plain
prompts, dropdowns and stop/warning/information alerts survive. Defaults allow blanks
and hide prompts/alerts. Invalid values and caches can survive.

| Rule | Supported inputs and limits |
| --- | --- |
| Literal bounds | XML decimals. DATE starts at serial 61 in 1900 or 0 in qualified 1904 comparisons. Calc can treat bare zero as an omitted interval bound. |
| Live bounds | One cell, supported name or scalar expression. DATE expressions and rolling times need the default epoch. Local DATE references rebase in either order. Excel can store edited January/February 1900 dates as numbers. Errors/name edits vary. Multi-cell, standalone text and array bounds need permission. |
| Custom | Scalar `is-true-formula` accepts nonzero numbers, rejects zero/errors and has editor-specific text coercion. Blank and blank-only rules can disable `allowBlank`. Calc can reject allowed blanks or caller-sheet names. |

**DATE and TIME bounds**

Automatic Calc A1 keeps blank policy on default-calendar DATE copies/reopen when
both bounds are absolute sheet-qualified cells and all mapped DATE intervals
use fixed sheet-qualified cells or literals. All six 1904 comparisons allow
absolute sheet-qualified cells. Calc tracks qualified same-sheet relative and
mixed singleton bounds. Other explicit relative singleton 1904 `>=` bounds need
permission. Per-cell blank checks track copies/inserts within 255 characters.

| 1904 DATE interval, either order | Blank policy |
| --- | --- |
| Two absolute sheet-qualified cells, or one and a decimal literal ≥1 | Either |
| Two decimal literals ≥1 | Deny |
| First-day fraction or signed midnight with another literal or absolute sheet-qualified cell | Either. Calc treats `+0`/`-0` as explicit midnight. |

Mixed DATE intervals need automatic Calc A1, a base below row 1 and right of column A,
one fixed sheet-qualified bound and one fully relative bound. The fixed bound must
be foreign except for same-row adjacent 1904 intervals.

| Relative DATE bound | Eligible intervals |
| --- | --- |
| Same-row adjacent | 1904 singletons and single-column groups. Default-calendar singletons deny blanks. |
| Farther on the same row | Either calendar, blanks denied. |
| Earlier row | Blank-denied 1904 singletons and single-column groups. Both operators track edits. |
| Later row | 1904 singleton with no competing row-offset interval. Deny blanks for same-column or diagonal inclusion/exclusion. Allow blanks only for inclusion with a bound one or two rows down and two columns to either side, or two rows down and one column right. Either order tracks edits with permission. |

Earlier/later-row profiles track copies, inserts (source-axis for later rows) and
renames using source-sheet geometry. Blank-denied 1904 adjacent `notBetween` singletons
with a fixed foreign cell sort either order. Other adjacent 1904 exclusions can accept
in-range values in Excel after reversal. At the 1904 origin with a later-row bound,
Excel can reject logicals for inclusion, accept them for exclusion or reject errors
Calc accepts. Default-calendar 0, 59, 60 and 61 stay numeric. Competing declarations
can leave singletons and 1904 earlier-row bounds on ordinary mapping.

Absolute local singleton DATE/TIME comparisons retain blank policy on cross-sheet
copies/reopen. For blank-denied DATE, a failing computed bound gives zero beside a
fully relative cell in either order. Singleton TIME takes fully relative local
bounds on any row or a relative bound paired with a literal within formula limits.

The TIME intervals below track copies, axis edits and renames in either calendar
with automatic Calc A1 and permission. Foreign bounds stay fixed to their sheet.
Stored errors can differ.

| TIME interval | Bounds and limits |
| --- | --- |
| Blank-denied singleton | Fully relative adjacent cell and fixed foreign cell. Both operators sort same-day times. Default-calendar legacy DATE declarations can coexist. An untracked 1904 DATE row offset disables tracking if bound on any sheet. Competing TIME declarations can also disable tracking. |
| Multi-row group, fixed bounds | Distinct fixed bounds on other sheets, either blank policy. Single-column groups add same-sheet bounds above/below, including straddling `between`. Straddling exclusions use ordinary mapping. Calc can check a neighboring row after deletion, Excel follows edits to same-sheet bounds above. Descending, blank, error or deleted bounds can change results. |
| Blank-denied multi-row group, relative bound | Fixed foreign cell plus fully relative same-row bound in either order, outside any multi-column recipient. Calc treats deleted fixed bounds as zero after reopen and can differ before. Wide inclusion can accept `FALSE` at zero beside a preceding blank and numeric foreign bound. |

**Grouped relative intervals**

With automatic calculation, grouped TIME and default-calendar DATE track row/column
inserts using two fully relative bounds and the first group cell as base. Same-row TIME
also tracks copies. Calc A1 supports the 1904 rows shown. Allow/deny/either refers to
blanks. Same-column above/below means the caller’s column in a multi-row group.

| Bounds relative to the group | `between` | `notBetween` |
| --- | --- | --- |
| Above-left and below-right of a multi-row group | Either | Allow. Default-calendar Calc A1 also permits denial if both translated ranges stay outside the group. |
| Above-right and below-left, outside a multi-row default-calendar Calc A1 group | Either | Either |
| Both above, same column | Allow, or deny in default-calendar Calc A1 | Deny, or allow in default-calendar Calc A1 |
| Both below, same column, default-calendar Calc A1 | Either | Either |
| Above and below, same column, disjoint group and translated ranges | Calc A1 DATE/TIME, either calendar and policy, with permission | Same as `between` |
| Opposite sides of a multi-column group on the base row | Allow. Calc A1 DATE also accepts denial. | Calc A1, either policy, both translated ranges outside group. TIME and 1904 DATE qualify, default-calendar DATE needs multiple rows. |
| Same row and side | Calc A1, either calendar and blank policy. TIME needs a multi-column group and disjoint group and translated ranges. DATE needs a multi-cell group and disjoint translated ranges, either order. | Same as `between` |
| Opposite sides on the same row, one column across multiple rows | TIME, either policy | Calc A1 DATE/TIME, either calendar and policy |

Same-side DATE needs permission. Either-calendar inclusion needs translated bounds
outside other rule bindings. Default-calendar Calc A1 accepts either order or shared
row/column spans when both translated ranges stay outside the group. Calc A1 1904
exclusions also accept two same-column bounds above or below and outside the group,
in either order and blank policy. Tracking treats blanks/errors as zero, rejects
numbers against text and keeps day fractions. Text and stored errors vary. Excel
edits are unverified for same-side and above/below two-relative-bound profiles.

With automatic calculation, singleton DATE/TIME comparisons can fix one axis and
follow the caller on the other, including cross-sheet copies. Errors count as zero
within the 255-character guard. Other mixed offsets use native references.

| Comparison | Mixed-axis behavior |
| --- | --- |
| Less-than | Can fix the row. Rejects numbers against text. |
| Greater-than-or-equal | Can fix the column. Treats `#N/A` bounds as zero. |
| Either of those | Either axis in default-calendar A1, with shorter guards when needed. |
| Calc greater-than, equal, not-equal | Either axis without relative displacement. Greater-than rejects numbers against text. Equality treats numbers as unequal to text, including formula-empty text. |

TIME singleton inclusion with a fixed local axis needs default-calendar automatic Calc A1
and permission. Deny blanks with a fixed left column on the earlier lower bound and
a relative upper bound later and leftward. Allow blanks with a fixed later row on
the leftward upper bound and a relative lower bound earlier and farther left.
A workbook name tracks the fixed recipient axis. Excel blank/typed edits are unverified.

**Lists**

Literal lists keep order, duplicates, empty/formula-like text, punctuation and
Unicode on collision-free very hidden sheets. Limits are 1,048,576 items of 32,767 UTF-16 units. Live lists take one area or supported name, including relative, whole-axis or
cross-sheet references. Cells/vectors may stay inline. Unqualified areas follow caller
coordinates on an existing base sheet (default first sheet, A1). Undefined references
stay unresolved. Named blanks can bypass Excel checks. Relative sheet displacement
and multi-sheet areas need permission.

| List source | Binding and copy behavior |
| --- | --- |
| Hidden absolute cells/vectors | ODF `none` or Calc `no` takes direct absolute vectors. Blank-denied Calc `no` adds unshadowed workbook names for absolute cells/vectors, including one fixed foreign alias. |
| Typed hidden foreign row/column | Needs permission, Calc `no`, allowed blanks, displayed Stop alert, explicit receiver and auto calculation. Direct absolute vectors of 2–16,384 entries reserve 48, 96, 256, 1,024 or 16,384. Excel needs `XMATCH`. Numbers/text stay distinct. Overflow rejects nonempty entries. Missing sources admit only physical blanks. Rows of any size and columns over 1,024 admit formula-empty text only with a blank or empty source result. Larger authored columns use typed Excel spills to the sheet row limit. |
| Hidden named foreign vectors | Calc `no`, allowed blanks, explicit A1 base and permission. Up to three worksheet-local aliases to a fixed foreign vector, optionally ending in a direct unshadowed workbook range. Workbook chains allow 64 unshadowed names. Reserve 16,384 entries. |
| Hidden caller-row/column vector | Blank-denied Calc `no` follows local spans of fixed columns/rows through source-sheet edits/deletion. A shown rule in the caller-row vector's original column band keeps both direct ranges with permission. |
| Inline `TRANSPOSE` with Calc `no` | Direct absolute vector of 2+ cells. Absolute rectangle needs an explicit sheet and base, denied blanks and permission. Showing can change order/captions. |
| Rectangles | Automatic calculation uses row-order `TOCOL` with General numbers. Direct caller-sheet copies need destination coverage. Explicit sources stay fixed. Computed lists can keep original sheet. |
| Fixed rectangles with permission | Fully absolute rectangles up to 256 initial cells track inserts. Direct explicit sheets, unshadowed workbook names/aliases, worksheet-local names and one-hop aliases qualify. Identical direct sources share projections, copied names track edits/rebinding. Other recognized fixed bindings warn and omit. |
| Workbook-named vector, fixed sheet and column | Relative row ends follow validated row on source/receiver, including same-sheet copies. Name edits and sheet renames stay live. |
| Workbook-named vector, fixed source row | Relative column ends follow copies. Source-row edits stay live within one sheet or on one other sheet with a direct name. Separate receiver rules with disjoint bases can share when caller columns are range ends. Direct worksheet `SUM` and scalar `INDEX` stay live. Retargets must keep column offsets. Other shared consumers/aliases use ordinary mapping. |

Hidden fixed Calc rectangles need a foreign A1 base and support 64 unshadowed
workbook aliases with Calc `no` and blanks allowed, two otherwise. Physical blanks
qualify. Formula-empty text needs an empty source slot. Calc can drop copied local
qualifiers on save. With blanks allowed, retargets past 256 rectangle cells or 16,384
vector entries reject nonempty entries. Larger blank-denied Calc `no` retargets can
need reopen. Inserts can affect other projections.

Excel rectangle spills reach the row limit, may pass denied blanks and can differ
on Booleans, zero, one and errors. Up to 64 aliases track text/blank copies, inserts,
renames and rebinds through reopen. Fixed worksheet-local lists independently track
same/cross-sheet copies, renames and retargets independently of destination rules.

`OFFSET` fixes one dimension at one. `INDEX`/`IF`/`CHOOSE` return cells, vectors or
caller-relative rectangles. Names use rule scope. Relative inputs and `INDEX` positions
follow the validated cell. `OFFSET` anchors and one-axis `INDEX` keep ranges/aliases.
Selector lists, inline `OFFSET` geometry and projected `INDEX` positions each allow one
`LET` scope. Inline `LET` with fixed-sheet relative coordinates needs permission.
Out-of-grid rectangles give `#REF!`. Other out-of-grid bindings may need permission.

Lossy inline `FILTER` needs auto calculation and two aligned absolute vectors of
2–256 cells on one/two sheets, with matching orientation and starting row/column.
Fallbacks take literal text, finite signed decimals or `TRUE()`/`FALSE()`. Empty text
fallback needs denied blanks and admits formula-empty text. Zero matches without
fallback, mask errors, edited length mismatch, reserve overflow or more than one
extra source cell reject nonblank entries. Named `FILTER` is unsupported.

Sorted one-cell dropdowns stay live for a direct cell or up to 64 unshadowed workbook
aliases to one absolute cell on an explicit sheet. Name edits stay live while the
binding ends at one cell. With permission, one worksheet scope takes a fixed cell or
up to three aliases there. A physical blank can show zero in Calc and an empty caption
in Excel. Calc can accept zero and stored errors for a blank source where Excel rejects
them. Calc saves can strip worksheet qualifiers, making Excel reject valid choices on
reopen. Other sorted lists keep authored order with a warning.

Rich messages and macros need permission. UTF-16 limits are 32 for titles, 255 for
prompts/numeric operands, 224 for errors and 8,192 for formulas. Adjacent bindings share rectangles,
including full-grid blanks. Missing/duplicate IDs, invalid flags and late definitions
fail. Loss mode omits unsupported rules with a diagnostic.

### Filters

Representable database names become defined names. AutoFilter takes one row-oriented
header rectangle per sheet. Zero-based fields use AND. Each field takes two same-type
comparisons or OR text selections, with selections overriding condition attributes.
Numeric/text comparisons, begins/contains/ends and negations, and empty/nonempty
tests qualify. Literal wildcards are escaped.

Cross-column OR, excess clauses, case-sensitive text, regex, ranking, advanced/copy
filtering, deduplication, extra ranges, headerless or column filtering, and mixed,
temporal, logical, error or merged domains need permission. Unsupported predicates
are omitted whole, and buttons can survive. Sorting, connections and subtotals have
separate diagnostics. Caches take text or float/percent/currency.

Criteria set `filterMode` independently of visibility. Hidden rows outside the
range and repeats crossing its boundary keep manual flags with warnings.
Editor collation/coercion varies. Structured tables are outside the profile.

## Printing and views

### Print layout

Table, master and page styles inherit within a part. Print settings keep absolute
single-sheet area unions, paper/orientation/margins, page order/first page,
centering, grid, headings, end comments and contiguous top/left titles.

| Layout | Support and limits |
| --- | --- |
| Paper/margins | Zero margins by default, or 2 cm for referenced Calc layouts without workbook defaults. Decimal-inch sizes include A2–A6, ISO B4/B5, JIS B5/B6, C3–C6, C65, DL and #9–#11 envelopes. Standard sizes also identify #9–#12 and #14. |
| Breaks | `fo:break-before`/`fo:break-after` inherit, repeat and reset with `auto`. Adjacent declarations share a full-axis break. Grid edges skip empty pages. Breaks survive style edits and fitting can suppress them. Excel/XSD limit 1,024 per axis, SDK 1,022 rows and 1,023 columns. Column flow needs permission. |
| Pagination | Integer scales 10–400%, independent or one-page fitting, first-page/fit counts through 32,767. With permission, total 2 fits an explicit multirow column 1 wide × 2 tall on portrait Letter without printed notes/headers/footers. Other totals use 100%. Rounded/clamped scales, side layouts, master sequences, separate display/graphics policies and custom sizes need permission. Excel ignores custom sizes. |
| Header/footer variants | Rich aligned multiline content, first/even, blank and ordinary fallback. Disabled empty variants share the ordinary story when both roles use it. Excel may show Calc-clipped lines. |
| Header/footer height | Fixed height reserves scaled margins/gaps including blanks. Fitting needs permission. Automatic takes the larger minimum/gap. If both zero, one ordinary line reserves its largest font at 100% without fitting. Edits can reflow. |
| Fields | Live page number/count, sheet name, file name/path and plain date/time. Calc generated two-decimal style stays live with canonical date or nanosecond time caches. Fixed, adjusted, unknown, formatted or explicit fields keep warned caches. |
| Header/footer formatting | Calc automatic styles keep `101% 58%`, `-101% 58%`, `0% 100%`, transparent backgrounds and image resets. Other positions, Latin fallback for live names/dates, fractional sizes, automatic color, images, tables, dynamic size/spacing, borders and painted backgrounds need permission. Encoded variants up to 255 UTF-16 units, truncated at command/scalar boundaries. |

Calc print titles use a diagnosed snapshot if they fit and start without `+` or
`-`. Characters include printable ASCII, Latin-1, Latin Extended A/B/Additional
letters, en/em dashes, curly double quotes and ellipses. Other titles keep
diagnosed literals/caches.

Printer defaults take empty `PrinterName`/`PrinterSetup`, enabled
`AllowPrintJobCancel` and disabled `PrinterPaperFromSetup`. Others need permission.

### Saved views

Views keep selections/scroll, origin-relative freezes, preview/zoom and grid,
header, zero, outline and tab flags. Fixed heights include blank rows.
Dynamic fitting and conflicting view/print zero flags need permission.

| Setting | Mapping and limits |
| --- | --- |
| Panes/zoom | Movable panes keep origins, active pane and positive twips per axis. Page-break preview uses sheet zoom. Legacy pixels, mixed freeze/split and other preview splits use active-pane scroll with permission. Zoom defaults to 100% (60% preview), warns on clamping to 10–400%. |
| Outlines | With permission, row groups keep cells/formulas/visibility and seven levels. Boundaries/collapse can differ. Column groups keep definitions/visibility with a warning for lost controls. |
| Active/hidden tabs | Hidden sheets keep cells/references. A hidden active tab selects the next or nearest preceding visible tab. An omitted active tab selects the first visible tab. All-hidden workbooks open the first tab with permission. |
| Tab colors | Inherit table-style colors, including black and older OpenOffice spelling. Conflicts keep standard color with permission. |
| `ShowPageBreaks` | Independent sheet guides. Excel pagination queries can initialize them. Calc drops the hide flag on resave. View-scoped flags need permission. |
| `GridColor` | 24-bit RGB and `-1` reset in a 64-color palette. Visibility, cell RGB and automatic foregrounds stay independent. Other alpha colors need permission. |
| `VisibleAreaLeft/Top/Width/Height` | Embedded window on first view's sheet. Twip-rounded widths/cached heights include blank repeats and hidden dimensions. RTL mirrors horizontal offsets. Missing/zero dimensions use defaults. Partial cells snap with warnings. Unknown/out-of-space geometry needs permission. Out-of-bounds rectangles fail. |

View flags need unique typed Booleans. Unmapped keys/registries are diagnosed.

### Workbook settings

Excel A1 string references and scalar worksheet `INDIRECT` stay active. Calc
combined A1 takes both sheet separators. Other editors can reject dots.
Excel R1C1 uses explicit R1C1 arguments in scalar `INDIRECT` and generated
references. Other modes need permission.

| Setting | Mapping and limits |
| --- | --- |
| `ScriptConfiguration` | Workbook (`*doc*`) and sheet `CodeName` separate from display names, max 31 UTF-16 units. Empty/unassigned names stay absent. Incompatible/case-colliding names warn and omit. Missing sheet bindings, duplicates and malformed scalars fail. Macro projects are unsupported. |
| `LinkUpdateMode` | Never (0), automatic (2), application-selected (3). Prompt (1) keeps application selection with permission. Links stay unopened. Calc reports application selection on import. |
| Resolution/saving | Nonpositive `ImagePreferredDPI` disables resolution. Native saves disable `EmbedFonts`/`IsDocumentShared`/`EmbedOnlyUsedFonts` and enable three script selectors. Positive DPI, opposite settings and embedded fonts need permission. |
| `LoadReadonly` | Independent of modify verification, protection and calculation. Nonzero legacy 16-bit `ModifyPasswordHash` keeps `Unknown` verification, zero omits it. Other forms keep the recommendation with permission. Cells stay unencrypted. |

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
