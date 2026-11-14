# Qualification and declared limits

Lokad.OdsOox has one managed conversion path for ODS to XLSX and one for ODT to DOCX.
The supported profiles are [spreadsheets](spreadsheets.md) and [text documents](documents.md).
They define the mapped features, representation limits and diagnosed exclusions. A successful
conversion applies to that declared profile; it is not a certificate of universal Office parity.
Packages remain local development artifacts until publication is explicitly requested.

## Required delivery checks

A delivery uses a locked dependency restore, a zero-warning Release build and the full tests on
both `net10.0` and `net11.0`, followed by `dotnet pack` and `tools/verify-package.ps1`.
Windows and Linux results are recorded separately. The installed consumer restores the exact
package into its own directory/cache outside the checkout and exercises both document families
on both target frameworks. Only the runtime project produces NuGet packages.

The receipt binds the source snapshot, target frameworks, actual binaries, package/symbol hashes,
packaged documentation and consumer inputs. A configured CI workflow is distinct from an executed
run. Extracted source without Git metadata is bound through its file manifest and exact assets;
it is not relabeled as a checkout with an embedded revision. Failed and interrupted runs remain
separate from a successful fresh qualification.

The build SDK in `global.json` is prerelease .NET 11 RC3. .NET 11 is the primary performance
target; .NET 10 remains supported. Reference converters, the Open XML SDK, published schemas,
renderers and benchmark dependencies are development tools, never runtime dependencies.

## Coverage assessment

| Area | Mapped profile and independent controls | Declared boundary |
| --- | --- | --- |
| Package/XML safety and ownership | ZIP identities/checksums/paths, manifests, safe XML, borrowed streams/budgets, refused admission, cancellation and held I/O | Encryption, ZIP64 and non-seekable input fail; partial output is discarded |
| Spreadsheet values and formatting | Typed scalars, exact caches, blank/empty distinction, sparse/repeated data, merges, inheritance, rich text and conditional styles | Unmapped scalar domains, style effects and predicates require the documented failure/loss policy |
| Spreadsheet formulas and names | Token/reference grammar, quoting, scoped aliases, relative bases/axes, whole axes, errors and original caches | No evaluator, external lookup, general dynamic reference construction or worksheet-displacement mapping |
| Spreadsheet editing controls | Literal/named/live-area validation, omitted first-sheet A1 bases, filters, criteria and saved visibility | Remaining date/time/general predicates and protection behavior require diagnosed loss; early-calendar value dependencies fail under both policies |
| Spreadsheet presentation | Print geometry/options/areas, header/footer variants, multiple views, frozen panes, PNG/JPEG anchors and cell notes | Movable splits, vector/chart/object content, image effects and richer annotation behavior have explicit exclusions |
| Document content and structure | Paragraphs/styles, lists/counters, table-cell cascade, merges/repeats, navigation, pictures, headings and TOCs | Unmapped blocks/inline subtrees can lose their complete contents only with explicit loss permission |
| Document pages and stories | Page/master geometry, sections/columns/breaks, header/footer variants and notes | No pagination engine; linked/protected/conditional section and unrepresented layout behavior are diagnosed |
| Document fields and metadata | Page/cross-reference/temporal/property fields, literal string variables, static user variables and basic sequences | General computed dataflow, database/user-context fields, tracked changes and equations remain diagnosed exclusions |
| Performance and portability | Qualified generated/composed workloads, complete finalization, cold/resident observations and separate admission policies | Shared-machine observations do not establish stable speed, allocation or retained-memory superiority |

The detailed profiles and authored fixtures remain authoritative for each property and fallback.
Conversion preserves supported stored state rather than recalculating filters/formulas, fetching
external data, regenerating indexes or inventing editor/pagination behavior. Flattened inheritance,
bound list ancestors and converted variable occurrences have the documented editing limits.

## Explicit exclusion fixtures

The repository's `tests/fixtures/features/boundaries/` contains original MIT fixtures for these
assessed boundaries:

- Spreadsheet sheet/cell protection, vector shapes and SVG media, an inline bar chart and an
  external object, an external-data formula and a date-validation predicate.
- Document protected/linked sections, a user-context author field, a database field, an equation
  and tracked changes.

Every fixture must fail with `UnsupportedContent` in strict mode. Lossy conversion must issue
warnings, retain the independently expected surrounding cells/paragraphs and produce a target
that passes SDK/OPC checks. Protected/linked cached section text, active inserted text, an omitted
external formula's cache and a rejected validation's stored numeric value have additional checks.
The same borrowed budget is reused after strict failure. SVG is accepted only by the development
fixture packager to test its runtime exclusion; it is not a supported production image format.

Published ODF schema checks apply to the actual source files. Source validity, diagnosed loss,
native target validity and retained surrounding content are separate facts. These negative
fixtures do not claim semantic fidelity for the omitted feature or its cached subtree text.

## Reading comparison evidence

Keep the following results separate:

1. Complete archive byte equality.
2. Exact entry-payload equality and separately reported ZIP-envelope differences.
3. Normalized package equality under an explicit metadata allowlist.
4. Independent semantic checks of the resolved live package graph and original content.
5. Actual editor behavior and rendered appearance.

The current metadata allowlist is empty. Changed text, caches, source ranges, names, units,
formatting, controls or relationships are not metadata exceptions. Equivalent representations
need complete resolved-content evidence; equal byte lengths or present-but-unused canonical parts
cannot establish equivalence. Schema-valid mutations must still fail the relevant intent check.

Native and reference outputs have documented package and rendering differences. Reference import
or export can also change content; those findings are adjudicated against authored expectations
and specifications. A failed reference process with an inspectable output remains a failed run.
Missing editor/reference/render evidence is unavailable evidence, never a skipped green result.
In-memory validity and forced recalculation probes do not certify Excel dropdown UI, future
editing, paste/delete policy or visual equality.

See the [conversion baseline](conversion-baseline.md), fixture READMEs and
[benchmark scope](benchmarks.md) for the evidence contracts and retained limitations.
