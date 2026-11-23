# Feature fixtures

Original MIT-licensed ODF sources supplement the frozen corpus. They specify supported source
intent and diagnosed exclusions; they are not reference-generated expected outputs.
`expectations.json` contains independent content expectations. Optional `<name>.ods.parts/` or
`<name>.odt.parts/` sidecars supply styles, settings, metadata and original analytic image/font assets.
The generated manifest uses the source content's declared ODF version.
Spreadsheet `fontFaces` intents can omit `cells` to check font/color bindings independently
from scalar content; text selections follow inline or live shared-string runs.
Spreadsheet `calculations` intents check live results and operand edits independently of saved
`cells`; top-level intent fields must be known and unique.
Shape intents default to geometry, paint and text checks together. `shapeAspect: "geometry"` or
`"text"` separates those checks while retaining live shape identity and attachment checks.

## Spreadsheet sources

Names below use the suffix `.ods.xml`.

| Source | Independent intent |
| --- | --- |
| empty-scripts | Original cells under empty script/event registries; shared `empty-scripts-expectations.json` |
| basic-shapes | Native rectangle/ellipse/line geometry, physical rounded corners, paint, metadata and styled labels; independent cell and drawing intents in `basic-shapes-expectations.json` |
| drawing-groups | Nested editable groups with shapes, a picture and a live chart. Covers sheet anchors, fixed and resizing cell anchors, and repeated placements. |
| document-shapes | Native Word shapes, nested groups and a grouped picture. Covers page, inline and paragraph anchors, physical geometry and editable labels. |
| document-text-frames | Editable inline, floating, first-page and grouped text frames with fixed or content-sized height. Checks frame stories, outer content and geometry independently. |
| linked-text-frames | Independent named body and header chains. Covers forward references, continuation order and retained story content. |
| initial-page-style | Implicit initial page size and margins, first-page and recurring story bindings, and separate body text. |
| explicit-pages | Mixed page masters, a blank body page, drawings in non-page XML order, and an editable text chain spanning pages. |
| writer-note-starts | Writer's effective footnote and endnote starts, independent of editable note bodies and custom marks. |
| shape-wrapping | Inherited/default/reset wrap policies, empty-shape text insertion and hard breaks; exact geometry, labels and independent cells in `shape-wrapping-expectations.json` |
| shape-direction | Horizontal, Asian vertical and sideways flow, paragraph base directions and page inheritance; exact labels, geometry and independent cells in `shape-direction-expectations.json` |
| page-break-guides | Stored guide policy on both sheets, independent manual boundaries and original cells/caches in `page-break-guides-expectations.json` |
| circle-geometry | Circle/ellipse centers, radii, bounding boxes, zero sizes, negative positions and separate cells/labels/paint; independent `circle-geometry-expectations.json` |
| partial-ellipses | Open arcs, chords and sectors; angle units/turns, circle/ellipse bounds, repeated cell endpoints and independent contour/resizing checks in `partial-ellipses-expectations.json` |
| text-boxes | Editable fixed text frames, inherited paint/text styles, late metadata, empty insertion defaults, shadows and repeated anchors; independent `text-boxes-expectations.json` |
| polygon-paths | Original open/closed vertices, view boxes, paint, labels and stored cells with independent geometry/content intent in `polygon-paths-expectations.json`; source/native editor rendering remains separate |
| bezier-paths | Original cubic/quadratic/compound contours with separate geometry and stored-cell checks; `bezier-paths.native.xml` supplies independent equivalent native contours |
| number-formats | Exact values/units, calendar conversion, scientific/decimal/currency pictures and source-scalar records; date-picture tokens have a separate intent |
| number-locales | Explicit US/UK English, French and German pictures; locale bindings and stored values have independent intents |
| collapsed-cell-paragraphs | Native empty trailing cell paragraphs, ordinary empty rows, multiple paragraphs, whitespace and anchored pictures |
| fractions | Fixed/improper/mixed fractions, independent variable limits and alignment; scoped styles, formula caches and percentage/currency units have separate intents |
| formulas | Cross-sheet references, quoted names, scopes, unions, cache types/absence and recalculation |
| time-formulas | Fractional, negative, multi-day and extreme finite durations; typed operands/errors, unchanged stale caches and independent rational calculation/operand-edit intent; separate `time-formulas-expectations.json` |
| hour-formulas | Fractional-day clock hours, negative/large serials, text-time coercion, typed errors and unchanged caches; independent original/edited calculations in `hour-formulas-expectations.json` |
| clock-components | Rounded-second MINUTE/SECOND policy, signed serials, half ties, ISO fields and typed errors; separate stale caches and original/edited calculations in `clock-components-expectations.json` |
| current-date-time | Live TODAY and NOW, named expressions, manual calculation and stale or missing caches |
| error-fallback | Live IFNA selection, other errors, blank versus empty text, and saved caches |
| text-join | Live rectangular TEXTJOIN inputs, cycling delimiters, empty handling, errors and saved text |
| concat-formulas | Live CONCAT ranges in row order, omitted operands, wide calls and independent cached text |
| hyperbolic-formulas | Live scalar hyperbolic functions, inverse domains, reciprocal zero and magnitude handling, and independent caches |
| angle-formulas | Live principal arccotangent and degree/radian conversion, with typed operand edits and independent caches |
| unicode | First code points of live scalar text, normalization-sensitive input and saved caches |
| reference-predicates | Live reference identity and formula-presence checks, including equal-value edits |
| error-type | Standard error classes, live operand edits and separately checked saved values |
| value-projection | Live N and T scalar results with type-changing edits and independent saved values |
| bitwise-formulas | Live 48-bit masks and signed shifts, including wide shifts, numeric coercion and saved values |
| conditional-branches | Live IFS and SWITCH selection, defaults, error results and cross-sheet edits |
| rolling-date-validation | Native date rules with live clock bounds and fixed day offsets |
| live-clock-offsets | Date rules with editable offsets, repeated caller-relative bindings and independent saved values |
| date-formulas | Gregorian boundaries, year window, field truncation/rollover, typed operands/errors and unchanged stale caches; independent calendar calculation/operand edits in `date-formulas-expectations.json` |
| calendar-parts | Gregorian YEAR/MONTH/DAY, negative and fractional serials, ISO dates/date-times, typed operands/errors and separate stale caches/live edits in `calendar-parts-expectations.json` |
| day-differences | Live DAYS operands, numeric fractions, Gregorian and mixed inputs, errors and independent cache checks |
| month-offsets | Live EDATE and EOMONTH operands, Gregorian month ends, negative offsets, date bounds and independent caches |
| days360 | U.S. and European day counts, reversed dates, February ends, scalar edits and independent caches |
| datedif | Six editable interval units, Gregorian rollovers, invalid inputs, and original caches |
| yearfrac | Five editable day-count bases, leap years, February month ends, and original caches |
| calendar-differences | Signed week, month and year intervals, calendar boundaries, editable modes, and original caches |
| calc-calendar-sizes | Month and year lengths, 53-week years, numeric leap-year flags, editable dates, and original caches |
| value-type | Evaluated scalar types, literal and computed arrays, range intersections, edited operands, and original caches |
| networkdays | Inclusive workday counts, live holiday and workweek ranges, the 1900 boundary, operand edits and independent caches |
| workday | Signed workday offsets, fractional inputs, editable calendars, both directions across the 1900 boundary and independent caches |
| business-day-intl | Calc's business-day aliases, live weekend codes and masks, quoted holiday arrays, rounding and independent caches |
| weekday | All ten weekday modes, early/negative/large serials, binary boundaries, typed operands/errors and independent stale caches/date and mode edits in `weekday-expectations.json` |
| shape-shadow | Inherited/reset shadows on two sheets, signed physical vectors, opacity, hidden/transparent and mirrored-line controls; geometry/text and original cells have independent intent |
| image-shadow | JPEG, encoded-alpha PNG and SVG picture shadows; image/shadow opacity, mirrors, original bytes, geometry and cells have independent checks |
| note-shadow | Inherited/reset note shadows on two sheets; signed offsets, fractional/zero opacity and hidden notes; live VML effects and original cells have independent intent |
| document-image-shadow | Inherited picture shadows in body/repeated/header placements, SVG fallback, mirrors and independent image/shadow opacity; media/geometry/text and effects use separate live intent |
| weeknum | Conventional/ISO weeks, all ODF modes, year/fraction/binary boundaries and typed operands; live calculations and operand edits remain independent of stale caches |
| wildcard-matching | Whole-cell patterns, escaped punctuation, mixed types, blanks, Unicode/newlines and unchanged caches; independent matching calculations and operand edits in `wildcard-matching-expectations.json`; active patterns require REGEXTEST |
| native-errors | ODF 1.4 errors versus identical text, unchanged stale caches and independent calculation/operand edits; separate `native-errors-expectations.json` |
| calc-error-caches | Calc extension error caches stored in the paragraph, identical ordinary text and independent live edits |
| spreadsheet-automatic-color | Cell/rich-run automatic selectors, dormant RGB, inherited resets, blank/numeric/formula cells and separate color/content intent; separate `spreadsheet-automatic-color-expectations.json` |
| spreadsheet-script-fonts | Three font profiles, scoped aliases, independent span metrics, weak/control characters, fixed literal pictures and note/header runs; separate `spreadsheet-script-fonts-expectations.json` |
| spreadsheet-alignment | Fixed/value-type selectors, independent inheritance, boolean/error alignment and separate alignment/content intent; separate `spreadsheet-alignment-expectations.json` |
| document-line-numbers | Native intervals, distance/restart policy, character formatting, inherited inclusion/reset and separate text intent; separate `document-line-numbers-expectations.json` |
| criteria | Typed COUNTIF/SUMIF predicates, escaped literals, errors, sum-area geometry and recalculation independent of stale caches; separate `criteria-expectations.json` |
| multiple-criteria | COUNTIFS/SUMIFS conjunctions, typed operands, selected sum errors and operand edits; separate content/cached-value and calculation intents in `multiple-criteria-expectations.json` |
| regular-polygons | Signed star sharpness and convex/concave contours; independent high-precision vertices, cell content and label expectations in `regular-polygons-expectations.json` |
| sumproduct | Typed matrix products, shape checks, broadcasting, nested reductions and operand edits; separate caches/calculations in `sumproduct-expectations.json` |
| regional-formats | Regional Gregorian dates, literal currencies and fixed-denominator fractions across 65 locales, with separate locale and value checks |
| spanish-formats | Fixed Spanish regional IDs on Gregorian dates, literal currency and fractions |
| arabic-hebrew-formats | Fixed Arabic and Hebrew locales, Gregorian dates and Arabic-Indic digits |
| tagged-formats | BCP 47 macroregions and explicit Serbian and Chinese scripts, with separate locale and value checks |
| live-column-charts | Embedded column chart with forward cross-sheet ranges, separate layout and binding checks, and an authored manifest |
| live-bar-plots | Clustered bars, stacked columns and percentage bars with live ranges, bar spacing and independent tick labels |
| live-area-charts | Overlapping, stacked and percentage areas with live worksheet ranges and native paint |
| live-radar-charts | Radar with lines, markers or filled polygons, live worksheet ranges and independent axis directions |
| stacked-line-charts | Native line stacks with live worksheet ranges and an explicit zero policy for empty cells |
| live-column-line-chart | Clustered columns and two editable lines on shared axes, including a named axis attachment and a marker |
| stacked-column-line-chart | Stacked columns with ordinary lines on shared axes and distinct live ranges |
| secondary-column-line-chart | Column and line series on two independent value scales with one set of categories |
| live-line-charts | Live ranges and titles, optional categories, blank and hidden-cell policies, and a linear trendline |
| live-scatter-charts | Numeric XY axes, shared and independent ranges, unequal vector lengths, and six editable trendline types |
| live-chart-error-bars | Independent X and Y error ranges on a separate sheet, fixed and percentage bars, and signed directions |
| live-pie-charts | Live pies with point paint, series and slice offsets, and metadata |
| live-doughnut-charts | Live rings with Calc circle series, slice paint and offsets, hole size and plot layout |
| average-criteria | Conditional averages, omitted/blank/text/logical values, selected errors and area geometry; separate cache and live-calculation intents in `average-criteria-expectations.json` |
| criteria-extrema | Calc MINIFS/MAXIFS, typed selections and equal rectangular ranges. Checks saved values and recalculation after edits. |
| search-literal, search-wildcard, search-regex-literal | SEARCH positions by workbook matching mode, with live needle, text and start edits. Saved caches and Unicode character positions have separate controls. |
| lookups | First-match positions and typed results across vertical/horizontal areas, escaped literals, duplicate keys and recalculation independent of typed saved caches; separate `lookup-expectations.json` |
| live-lookup-indexes | Editable exact lookup result indexes, boundary errors and independent saved caches |
| extended-lookups | XMATCH and scalar XLOOKUP with live keys, omitted arguments, ordered search and independent cached results |
| single-lookups | Typed one-cell MATCH/VLOOKUP/HLOOKUP and COUNTIF/SUMIF, selected errors/empties, array context and independent content/calculation/operand-edit intent; separate `single-lookups-expectations.json` |
| hyperlinks | External/internal targets, exact linked text/fonts, relative package escapes and repeated bindings |
| print | Inherited paper/margins/scaling, areas/titles, scope and cells excluded from printing |
| views | Multiple views, active/selected sheets/cells, scrolling, frozen origins, zoom and display flags |
| protection | Password-free sheets, independent lock/formula hiding, inherited resets and row/column/blank-cell bindings; separate `protection-expectations.json` |
| permissions | Independent selection, insert/delete, filter/pivot policies, empty/absent/inactive defaults and cell/password composition; separate `permissions-expectations.json` |
| conditional-protection | Lock/formula-hiding transitions, inherited resets, protection-only differential identities, protected/open sheets and inert direct flags; separate `conditional-protection-expectations.json` |
| diagonal-borders | Independent directions, shared paint, inherited resets, repeated rows and sparse row/column defaults; separate `diagonal-borders-expectations.json` |
| conditional-diagonals | Grouped direction/paint changes, partial resets over different bases and scalar-independent global rule intent; separate `conditional-diagonals-expectations.json` |
| manual-page-breaks | Independent row/column boundaries, before/after equivalence, repetition, inherited resets, grid edges and fitting; separate scalar and break intent in `manual-page-breaks-expectations.json` |
| sheet-direction | Horizontal table/page modes, defaults, named inheritance, aliases and explicit resets; independent logical cells/merges and per-view direction in `sheet-direction-expectations.json` |
| underline-defaults | Native automatic thickness and text-color binding, independent single/double/none policies, inherited fonts, rich spans and typed cells; separate `underline-defaults-expectations.json` |
| sheet-password | Legacy sheet verifiers, zero/inactive keys, cell flags and stale caches on four sheets; separate `sheet-password-expectations.json` |
| configuration | Manual calculation, formula/cache/zero cells, and default print and save settings |
| code-names | Independent workbook/sheet code identities, empty/absent names and unchanged cell/formula caches; separate `code-names-expectations.json` |
| grid-colors | Configuration/view grid colors, shared palette bindings and unchanged cell colors/caches on both sheets; separate `grid-colors-expectations.json` |
| link-updates | Stored link-update policy, code identities, unchanged cell/formula caches and independent other-sheet intent; separate `link-updates-expectations.json` |
| file-sharing | Independent read-only recommendation and legacy modify-password verifier, both sheets and a stale formula cache; separate `file-sharing-expectations.json` |
| viewport | Embedded cell window, first-view sheet binding, nonuniform geometry and original cells outside the window; separate `viewport-expectations.json` |
| fonts / fonts-direct / fonts-coherent | Five family hints through aliases, direct names or both, with original bindings; shared `font-expectations.json` |
| inventory | Original RDF inventory terms, native document/styles bindings, typed cells and styles; separate `inventory-expectations.json` |
| print-headers | Left/center/right rich text/fields, first/even variants and body reservations |
| pictures | Original media, live drawing bindings, placement/order, anchors, mirrors and alternative metadata |
| svg-images | Author-ordered SVG/raster alternatives, per-frame fallbacks, repeats, opacity and independent cell/image intents; separate `svg-images-expectations.json` |
| theme-palettes | Twelve named RGB roles, Unicode palette names and independent scalar/font/palette bindings; separate `theme-palettes-expectations.json` |
| image-opacity | Inherited/default/fractional opacity, opaque/transparent resets and original PNG alpha/JPEG bytes; separate `image-opacity-expectations.json` |
| image-crop | Inherited and reset PNG/JPEG crops, signed outsets, resize-independent insets and original media |
| picture-transform | Ordered physical translations and rotations of fixed page-relative pictures |
| comments | Note authors/text/fonts, empty/repeated attachments, VML geometry and visibility |
| validation | Literal numeric/text-length rules, prompts/actions, repeated blank bindings and unchanged invalid data |
| temporal-validation | Date/time literal bounds, all comparisons, unchanged fractional dates/multi-day durations and native epoch; separate `temporal-validation-expectations.json` |
| validation-operands | Live cell/name comparison bounds, both operands, relative callers and base-sheet lookup; separate `validation-operands-expectations.json` |
| validation-expressions | Composed bounds, scoped/global names, caller axes, repeated bindings, quoted delimiters and duration arithmetic; separate `validation-expressions-expectations.json` |
| median | Odd/even aggregates, reference/scalar coercion, errors, composition, extreme values, stale caches and independent edits; separate `median-expectations.json` |
| multiple-rounding-formulas | Live `MROUND` and `QUOTIENT` with signed operands, adjacent binary values, zero divisors, and separate calculation and cache checks |
| directed-rounding-formulas | Live `CEILING` and `FLOOR` variants, sign and mode edits, near-multiple precision and stale caches |
| precise-formula-literals | Exact scalar and rectangular-array numbers, typed criteria and lookup keys, live edits and separate saved caches |
| elementary-math-formulas | Live roots, logarithms, inverse angles and exponentials with domain errors, typed operands and range reduction |
| modulo-formulas | Live remainders with signed divisors, rounding boundaries, operand errors and range reduction |
| power-formulas | Live exponentiation with zero and negative bases, error precedence, operator grouping and operand edits |
| power-matrix-formulas | Matrix overlap, singleton broadcasting, computed operands and implicit worksheet intersection |
| power-matrix-domains | Matrix exponentiation identities, odd roots, parity, coercion and error handling |
| permutationa-array-formulas | Element-wise rounding, singleton broadcasting, unequal ranges and editable operand types |
| irr-formulas | Guess-dependent roots, convergence errors, column order and editable `INDEX` selections |
| annuity-formulas | Editable present and future values, payments, timing and precision near zero rates |
| nper-formulas | Editable payment period counts, cancellation and extreme growth ratios |
| rate-formulas | Guess-dependent annuity rates, restarts, payment timing and small cash flows |
| amortization-formulas | Editable interest and principal, timing, fractional periods and small payments |
| cumulative-payment-formulas | Inclusive interest and principal totals, rounded bounds, timing, cancellation and underflow |
| fvschedule-formulas | Scalar and area coercion, editable selections, signed compounding, overflow and underflow |
| interest-rate-conversions | Nominal and effective rates, period flooring, live composition and precision at extreme scales |
| investment-growth-formulas | Editable growth rates and durations, signed ratios, tiny changes and extreme balances |
| constant-principal-interest | Editable equal-principal loan interest, zero periods, and scaled arithmetic for extreme operands |
| basic-depreciation-formulas | Editable straight-line and sum-of-years’ digits depreciation, signed periods and finite results with extreme inputs |
| declining-balance-depreciation | Editable fixed and double-declining balances, partial periods, salvage limits and extreme ratios |
| variable-balance-depreciation | Editable interval boundaries, live range selection, straight-line switching and small charges |
| mirr-formulas | Independent financing and reinvestment rates, column order, typed periods and error domains |
| xirr-formulas | Dated returns with restarts, live guesses, paired shapes and signed-payment validation |
| npv-formulas | Periodic discounting across ranges and matrices, skipped cells, live `INDEX` selection and independent cache and binding checks |
| xnpv-formulas | Dated cash flows, differently shaped sequences, named ranges and independent cache and binding checks |
| permut-array-formulas | Ordered products, large operands, overflow, broadcasting and editable selection counts |
| quantiles | Inclusive and exclusive interpolation, fractional quartile selectors, constant arrays, unions and live edits independent of saved caches |
| ranking | Rank ordering, duplicate and averaged ranks, separate edits to value, data and sort order, and stale caches |
| percent-ranking | Significant rounding, inclusive and exclusive ties, singleton samples, grouped unions and live precision |
| geometric-harmonic-means | Zero and error precedence, editable operands, grouped unions, and extreme positive values |
| trimmed-mean | Symmetric trimming, editable cutoff and samples, overlapping and cross-sheet unions, and cutoff error precedence |
| dispersion | Standard deviation, variance, mean absolute deviation and squared deviations share operand rows, exact-math expectations, edits and stale caches |
| distribution-shape | Sample and population skewness and excess kurtosis with editable data, short and constant sequences, mixed types, references and stale caches |
| paired-statistics | Correlation and population covariance with rectangular pairs, mixed types, edits and independent saved-cache checks |
| linear-regression | Live slope, intercept, R², forecast and standard error with independent saved caches |
| paired-squares | Three live sums of squares with shape, mixed-type and error checks |
| typed-statistics | Seven live aggregates with text, logical values, blanks and independent saved caches |
| japanese-era-dates | Short and long Japanese era names and years across transitions, with separate cell-value and format checks |
| thai-calendar-dates | Thai Buddhist and Gregorian dates in Western and Thai digits, with separate cell-value and format checks |
| minguo-calendar-dates | Taiwanese Minguo and Gregorian dates, era names and separate cell-value and format checks |
| subtotal | All 22 operation codes, nested subtotals, disjoint ranges, and independent cache and formula checks |
| order-statistics | SMALL/LARGE rank rounding, coercion, errors and live data/rank edits; caches and calculations checked separately in `order-statistics-expectations.json` |
| trailing-blanks | Explicit Word-compatible trailing spaces; original whitespace and native underlining/wrapping policies checked separately |
| custom-validation | Scalar predicates, blank/error policy, scoped names and repeated bindings; original cells and live criteria checked separately |
| validation-blanks | Typed and blank-only policies, live scalar bounds, repeated bindings and quoted local scopes; content and rules checked separately |
| list-validation | Exact literal choices, independent helpers, unresolved identities and original cells/names |
| relative-names | Authored offsets, caller sheets, scopes, aliases, whole axes and grid-edge errors |
| validation-sources | Live areas/name dependencies, relative callers, base-sheet lookup and original caches |
| validation-default-base | First-sheet A1 default bases, later-sheet callers, shadowed names and whole axes |
| filters | Field offsets, exact predicates/wildcards, controls, named areas and independent saved row visibility |
| conditional | Ordered rules, exact thresholds, differential properties, default cascade and original data |
| metadata | Author roles, exact custom values/types, stale statistics, collision-free generated names and unchanged cells on both sheets |

## Text-document sources

Names below use the suffix `.odt.xml`.

| Source | Independent intent |
| --- | --- |
| empty-scripts | Original paragraph text under empty script/event registries; shared `empty-scripts-expectations.json` |
| lists | Labels/counters, nesting, restarts/continuation, style inference and exact paragraph text |
| list-labels | ODF 1.4 named label templates, reordered/repeated ancestors, restarts, scopes, literal labels and outlines; separate stored-text and label intents |
| inline-list-labels | Producer inline templates equivalent to the named-template source; reuses its independent stored-text and label expectations |
| text-backgrounds | Separate paragraph/text colors, inheritance, transparent resets, nested spans and clear text over a colored cell; separate `text-backgrounds-expectations.json` |
| text-opacity | RGB/automatic opacity, inherited foreground binding, resets, invisible stored text and note/comment/header/repeated-cell effects; separate `text-opacity-expectations.json` |
| automatic-text-color | Automatic selectors, separately inherited RGB values, nested resets and dark paragraph/cell backgrounds; separate `automatic-text-color-expectations.json` |
| tables | Grids, merges/coverage, repeats, rich content, adjacent/nested tables and lists |
| table-cascade | Per-property cell/row/column/default lookup, empty declarations and explicit resets |
| table-row-heights | Inherited fixed, minimum and automatic row heights, repeated rows and explicit native cell-bottom spacing policies |
| document-links | Exact clickable extents, resolved destinations, bookmark ranges/remapping and repeated identities |
| hyphenation | Independent document/paragraph masks, inherited enabling/resets and a uniform consecutive-line limit; separate policy, limit and stored-text intents |
| capital-hyphenation | All-capital, lowercase and mixed-case words; independent stored text, paragraph masks, capital-word permission, consecutive-line limits and zero-zone intent |
| hyphenation-boundaries | Independent stored text, paragraph masks and page/column keeping; standard and explicit word/whole-line controls, inheritance and mode conflicts |
| hidden-text | Stored Unicode text and independent hidden/visible policies, inherited character/paragraph styles, nested visible resets and the fixed hidden condition |
| small-caps | Original character case, inherited small-cap/normal policies and nested resets, explicit 80% scale and font-metric line spacing |
| text-emphasis | Asian-only mark kind/position, mixed scripts, inherited styles and nested resets; separate stored characters and native-mark intent in `text-emphasis-expectations.json` |
| images | Original media, anchors/geometry/wrap, repeats, mirrors, metadata and picture links |
| svg-images | SVG-only and authored raster fallbacks in body/repeated/header/note pictures; separate content/image intents in `svg-images-expectations.json` |
| theme-palettes | Twelve named RGB roles and independent paragraph/font/palette bindings; separate `theme-palettes-expectations.json` |
| image-opacity | Default/named/automatic opacity, opaque/transparent resets and original PNG alpha/JPEG bytes; separate `image-opacity-expectations.json` |
| image-crop | Inherited and reset PNG/JPEG crops, signed outsets, resize-independent insets and original media |
| picture-transform | Ordered physical translations and rotations of pictures fixed to the worksheet |
| headings | Actual outline levels, numbering/counters, keep flags and distinct style-assignment metadata |
| pages | Master/page assignments, geometry, breaks, columns/restoration, numbering and region links |
| headers | Story variants/clearing, scoped styles, lists/pictures and part-local relationships |
| notes | Footnote/endnote calls, starts/custom marks, bodies, rich content and local relationships |
| footnote-separators | Live special-story bindings, relative length, paint, thickness, alignment and spacing; separate body/note and geometry intents in `footnote-separators-expectations.json` |
| document-comments | Point/range attribution, rich/list bodies and repeated attachments through live relationships, independently of main text; separate `document-comments-expectations.json` |
| document-insertions | Authored attribution, inline/paragraph membership, both accepted/rejected text views and repeats through live main/settings relationships; separate `document-insertions-expectations.json` |
| document-deletions | Inactive rich text, paragraph reconstruction, repeated bodies and attribution through live main/settings/styles relationships; separate `document-deletions-expectations.json` |
| revision-display | Markup visibility, empty revision-protection key, insertion/deletion history and current text/comments |
| form-protection | Form mode, unprotected section policy and stored text checked independently; separate `form-protection-expectations.json` |
| protected-sections | Editing boundaries and protected/unprotected regions, independently of stored text; separate `protected-sections-expectations.json` |
| collapsed-borders | Width-based visible edges across style weights, merges, repeats, resets and nesting; independent edge/text intents in `collapsed-borders-expectations.json` |
| page-gutters | Declared gutters, physical body margins, weighted columns, page defaults and resets; independent geometry/text intents in `page-gutters-expectations.json` |
| mirrored-pages | Odd/even physical margins and declared gutters; independent geometry/text intents in `mirrored-pages-expectations.json` |
| note-styles | Distinct reference/citation styles, existing paragraph formatting, custom markers and live note/style/settings bindings; separate `note-styles-expectations.json` |
| punctuation-settings | Independent compression/kerning policies, explicit run masks and live settings bindings; separate `punctuation-settings-expectations.json` |
| fields | Page/count and bookmark/note references, exact caches, locks and attachment positions |
| temporal | Scoped date/time pictures, language/color, fixed/live caches and escaping |
| metadata | Property types/precision, author roles, statistics and independent bound-field caches |
| inventory | Original RDF inventory terms, native document/styles bindings and styled paragraph text; separate `inventory-expectations.json` |
| fonts / fonts-direct / fonts-coherent | Five families and fixed/variable pitch through aliases, direct names or both; shared live-binding `font-expectations.json` |
| languages | Three script-language slots, property inheritance, full/script/variant tags and live style bindings; separate `language-expectations.json` |
| script-fonts | Three font selections, declaring-part/common aliases, nested inheritance/restoration and live style/font-table bindings; separate `script-font-expectations.json` |
| complex-formatting | Independent Latin/complex sizes, bold/slant, inherited resets and numeric weight aliases; separate `complex-formatting-expectations.json` |
| asian-formatting | Script-selected sizes, bold/slant, nested resets, supplementary CJK and text intent across native run splits; separate `asian-formatting-expectations.json` |
| relative-font-sizes | Named-parent percentages/offsets, three script sizes and nested restoration; separate `relative-font-size-expectations.json` |
| paragraph-pagination | Paired widow/orphan limits, inheritance/resets and live paragraph-style intent; separate `paragraph-pagination-expectations.json` |
| contextual-spacing | Two-sided spacing suppression, common/automatic style identity, mixed resets and direct mark formatting; separate `contextual-spacing-expectations.json` |
| line-height | Normal, proportional, fixed and minimum modes, grouped inheritance/resets and live native spacing intent; separate `line-height-expectations.json` |
| paragraph-direction | Horizontal writing modes, common/automatic inheritance and page resets, with live native direction intent; separate `paragraph-direction-expectations.json` |
| underline-defaults | Automatic thickness and text-color binding across paragraph/character styles, nested font changes, resets and tables; separate `underline-defaults-expectations.json` |
| text-autospace | Mixed-script boundary spacing, named/default/automatic inheritance and resets; separate `text-autospace-expectations.json` |
| next-paragraph-style | Live paragraph-style links, forward references, cycles, self/default links and contextual-spacing identities; separate `next-paragraph-style-expectations.json` |
| layout-settings | Printer-dependent layout, spacing compatibility and top-gutter policy; separate `layout-settings-expectations.json` |
| revision-session-ids | Original and saved document session IDs in the live settings table, with independent body text intent |
| custom-tabs | Effective inherited/replaced/reset stops, alignments, leaders, indent origins and default interval; separate `custom-tabs-expectations.json` |
| east-asian-line-breaks | Independent strict line-breaking and hanging-punctuation flags, default/named inheritance and resets; separate `east-asian-line-breaks-expectations.json` |
| character-spacing | Effective size-dependent kerning, physical spacing, nested resets and script-size selection; separate `character-spacing-expectations.json` |
| text-position | Automatic super/subscript, explicit shifts/heights, nested baseline resets and per-script font bases; separate `text-position-expectations.json` |
| settings | Empty view area, default print, database and save settings, web view, read-only recommendation, and layout flags |
| font-embedding-policy | Independent editor-save policies for embedding and common system fonts; unchanged text and separate policy intent in `font-embedding-policy-expectations.json`; selective font embedding remains unsupported |
| embedded-fonts / embedded-fonts-cff / embedded-fonts-symbol | Original TrueType/CFF and private-use symbol fonts, with four native variants; separate font-byte/binding, live run selection and body-text intents in the corresponding expectations files |
| variables | Assignment/getter bindings, static user values, sequence references and hidden caches |
| indexes | Heading selectors, named TOC ranges/titles and saved entries independent of generation |

`conformant/` contains variants distinguished from historical compatibility inputs by the
[source-schema audit](../SOURCE-SCHEMA.md). `boundaries/` contains historical exclusion inputs.
Sheet/cell protection and tracked insertion cases are strict positive controls; remaining strict failures/lossy
warnings prove exclusion handling.

The original MIT-licensed `OdsOox Fixture` fonts map `A` (U+F041 in the symbol family) to a rectangle,
triangle, diamond and plus. They require no installed font. Regenerate their deterministic bytes with development-only
FontTools 4.66.1:
`python tools/create-font-fixtures.py tests/fixtures/features/embedded-fonts.odt.parts/Fonts`.
Use `--format otf` with `embedded-fonts-cff.odt.parts/Fonts` for the CFF family.
Use `--symbol` with `embedded-fonts-symbol.odt.parts/Fonts` for the symbol family.
The `embeddedFonts` intent follows the live font table and part relationships, checks each original
font hash, variant and character-set binding, and accepts raw or correctly deobfuscated bytes.
Run selections can specify a zero-based `occurrence` to distinguish repeated identical characters.
Font data, run formatting and stored text have independent checks; none alone proves rendering fidelity.

## Run a fixture

After a locked restore and Release build, from the source root:

```powershell
New-Item -ItemType Directory -Force artifacts/fixtures | Out-Null
$tool = "tools/FixtureTool/bin/Release/net11.0/FixtureTool.dll"
dotnet $tool create tests/fixtures/features/filters.ods.xml artifacts/fixtures/filters.ods
dotnet $tool convert-ods artifacts/fixtures/filters.ods artifacts/fixtures/filters.xlsx strict
dotnet $tool validate artifacts/fixtures/filters.xlsx
dotnet $tool semantic artifacts/fixtures/filters.xlsx tests/fixtures/features/expectations.json filters
```

Use a fresh output path; conversion does not overwrite an existing target. ODT uses `convert-odt`.
Expected conversion failures report diagnostics to stderr and exit 1; discard their partial targets.
Use the corresponding net10.0 tool for that framework. Source schemas are checked separately:
target validation does not establish valid ODF input.

## What the checks mean

Intent readers follow live OPC relationships and compare original content, positions and bindings.
They do not consult converter internals or accept an obsolete canonical part as the live target.
Schema-valid mutations must fail the affected intent; equivalent representations are checked
separately from byte equality. Formula caches, invalid stored values and stale saved filter/index
state remain authored data. Conversion never recalculates them to satisfy the checker.

See the [spreadsheet](../../../docs/spreadsheets.md) and [document](../../../docs/documents.md)
profiles for native bounds, editing limits and strict/lossy behavior. The
[reference findings](reference-findings.md) summarize pinned compatibility evidence. Raw/payload/
normalized packages, source/target schemas, semantic intent and editor/render behavior remain
separate under the [fidelity policy](../../../docs/conversion-baseline.md). The allowlist is empty.
