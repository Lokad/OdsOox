# Spreadsheet conversion

`SpreadsheetConverter.ConvertAsync` implements the first ODS → XLSX path on .NET 10 and
.NET 11. ODT → DOCX is still pending. The build SDK remains the prerelease .NET 11 RC3 pin.
This is a development converter with the explicit support profile below, not universal Office
compatibility or byte parity with LibreOffice.

~~~csharp
await SpreadsheetConverter.ConvertAsync(
    input,
    output,
    new SpreadsheetConversionOptions(UnsupportedContentHandling.Strict),
    hostMemoryBudget,
    diagnosticSink,
    cancellationToken);
~~~

The host implements `IMemoryBudget` and `IConversionDiagnosticSink`. The runtime package
contains no host governor or default unbounded allowance. A small unbounded example adapter
is included in the repository's package consumer for development; it is not admission control.

## Ownership and failure

Input must be readable, seekable and positioned at zero. Non-seekable input fails with
`ConversionFailure.UnsupportedInput` before reading or reserving storage; staging is not
implemented. Output must be writable and initially empty. A seekable output must have both
position and length zero. Non-seekable output is supported, and the caller must provide it
at the beginning of a fresh destination. Input and output must be distinct streams.

Both streams remain open. Input position changes. Completion means every part and the ZIP
central directory have been written and the output has been flushed. There is no complete
output buffer or transactional rollback. Discard partial output on any failure/cancellation.
Storage owned by caller streams, including a growing `MemoryStream`, remains the caller's
responsibility. Do not concurrently mutate/dispose these streams or the budget's ancestor
scopes while conversion is running.

Diagnostics are streamed to the borrowed sink, which owns any retained messages. A diagnostic
contains a stable code, severity and source part/sheet/cell where available. Diagnostics have
small bounded locations/messages rather than copies of source payloads. Independent conversions
have no shared mutable converter state; a shared sink must serialize its own storage.

| Outcome | Contract |
| --- | --- |
| Refused admission | `ConversionException`, `ResourceLimit`, `MemoryRefused` |
| Invalid ZIP/XML/identity/value | `ConversionException`, `InvalidInput`, specific diagnostic code |
| Unsupported capability/version/encryption/format bound | `ConversionException`, `UnsupportedInput` |
| Strict unsupported content | `ConversionException`, `UnsupportedContent` |
| Explicit permitted omission | Warning sent to the sink; conversion may continue |
| Cancellation | `OperationCanceledException` |
| Caller stream failure | Original `IOException` family |
| Actual allocator failure | `OutOfMemoryException`, never relabeled as admission refusal |

Invalid method arguments use the usual argument exceptions. A diagnostic error is reported
before the corresponding `ConversionException` is thrown. Sink exceptions stop conversion.
Cleanup awaits outstanding users before releasing owned storage; cancellation is not proof
that an asynchronous read or write has stopped using a buffer. A successful subsequent
conversion can reuse the same borrowed root allowance.

## Implemented profile

Inputs declare ODF 1.2 or 1.3 in the content/styles and manifest roots. Packages use single-disk
ZIP32, UTF-8 part names and stored or deflate compression. The ODS mimetype must be first,
uncompressed, without a local extra field, and agree with the manifest. Entry identities,
local/central headers, manifest references and CRC checksums of consumed parts are validated.
DTD processing is prohibited and XML external resolution is disabled. No network link is
fetched and no macro is executed. ZIP64 and encrypted input fail explicitly. Output is also
ZIP32: 65,534 parts and sizes/offsets below the ZIP64 sentinel are format bounds, not work quotas.

Output uses transitional SpreadsheetML/OPC namespaces, fixed ZIP timestamps, deterministic
part/relationship order and UTF-8 XML with fixed newline handling. Worksheet names are
preserved; invalid names and case-insensitive duplicates fail instead of being renamed.
The default style is Arial 10, General format, with the required default fills/border/XF records.
Strings use inline encoding. No formula is inferred from a text value beginning with `=`.

| Feature | Strict behavior | Evidence |
| --- | --- | --- |
| Empty and multiple sheets | Preserved | Frozen `empty` input; generated multiple-sheet cases |
| Strings and Unicode | Preserved | Frozen `typed`; Unicode and escape controls |
| Blank versus explicit empty string | Preserved | Frozen `typed`, including the package consumer |
| Finite numeric scalars | Original trimmed numeric lexical value, without a double round trip | Frozen `typed`; numeric mutation controls |
| Boolean scalars | Native boolean cells, including false | Frozen `typed`; differs deliberately from the reference's numeric encoding |
| Paragraphs, repeated spaces, tabs, line breaks | Text preserved with XML whitespace protection | Sparse/repeated text fixture |
| Literal OOXML escape patterns and CR characters | Escaped to retain their literal text/value | Escape and CR controls |
| Repeated rows/cells and sparse blanks | Repeated values preserved; blank ranges advance coordinates without expansion | Million-row sparse case |
| Rectangular merges, including repeated horizontal merges | Ranges and covered-cell scalar data preserved; invalid overlaps/missing coverage fail | Frozen `merge`; independent grid and topology controls |
| Manually hidden rows/columns | Preserved; hidden blank rows are emitted, column ranges stay compact | Visibility/repeat controls |
| Header rows/columns | Contiguous print titles preserved with sheet-local names and quoting | Multiple-sheet print-title controls |
| Default column declarations and neutral row/column containers | Count/bounds validated; content order retained | Generated cases |
| Source styles, rich formatting, physical dimensions, page styles and view/freeze settings | Diagnose and fail | Frozen style and whitespace cases; geometry support is still partial |
| Formulas | Diagnose and fail | Frozen formula case |
| Date/time/currency/percentage/error value types | Diagnose and fail; no preservation mapping yet | Unsupported type boundary |
| Metadata, settings, images, comments, charts, other package parts/extensions | Diagnose and fail | Package and unknown-content controls |

Rows are limited to 1,048,576, columns to 16,384 and cell text to 32,767 UTF-16 code units.
Repeat counts use checked bounds before advancing coordinates or entering loops. There are
no fuel counters, cumulative allocation quotas or processed-byte limits.

`AllowLossy` permits dropping unsupported attributes, styles and unknown subtrees/parts, with
a warning for every encountered omission. Formula attributes are omitted while typed cached
values survive. Span formatting is dropped while its text survives; hyperlinks lose their
targets while visible text survives. Filter-hidden rows become manually hidden with a warning
because filter behavior is not implemented. Noncontiguous header ranges retain the first
print-title block with a warning; all cell content survives. Invalid merge topology fails in
both policies. Source metadata is meaningful content: omitting it is an explicit warning,
never a metadata-normalization exception. Unsupported scalar types, invalid input, encryption,
versions and target bounds still fail in either mode. Check the actual diagnostic stream;
permission for loss is not a claim that every unsupported feature has a useful fallback.

## Memory admission

The borrowed allowance is shared; conversion owns only its scopes/reservations. ZIP directory
and indexes are admitted before materializing retained entry objects. Shared streaming ZIP
primitives use framework deflate streams directly for asynchronous reads/writes on both targets.
Conversion-level ZIP/deflate buffers, XML part lookahead and retained names, output XML buffers, sheet/ZIP
metadata and current row storage are admitted separately. XML text is consumed in chunks;
XML lookahead grows before supplying additional token bytes, with headroom for framework
buffer expansion and attribute copies. Its high-water charge remains until reader disposal.

Rows keep compact repeated-cell records and release their scratch after their last awaited
write. Merge ranges and hidden columns are retained only for the current sheet. A lazily
admitted fixed-column interval index validates coverage and overlaps without expanding merge
heights or repeated blank ranges. Sheet names, print titles and output ZIP metadata stay
charged through finalization. Capacity
estimates include old/new overlap; reservations are grouped by owner, not created per cell.
Output-part buffer admission can refuse during final part writing. The ZIP central directory
working set is admitted through the retained ZIP metadata before it is finalized. Refusal
does not trigger retries, spilling or a different conversion algorithm. These are live-storage
estimates, not measurements of all framework allocations or a claim of exact memory coverage.

## Qualification boundary

The empty, typed and merge frozen inputs pass independent source-intent, OPC and Open XML SDK checks
through the public API. The exact local NuGet consumer converts the frozen typed ODS outside
the checkout with an isolated cache. Focused tests inject refusal at every admission request,
exercise malformed/duplicate/encrypted/broken packages, and hold parsing/finalization I/O open
while testing cancellation and ownership. Concurrent conversions overlap on one shared budget.
Governed and unbounded example hosts produce identical bytes.

For the two frozen minimal inputs, the .NET 10 and .NET 11 RC3 outputs on Windows matched both
raw bytes and uncompressed parts (2/2). Against LibreOffice: raw equality 0/2, part equality 0/2,
normalized equality 0/2 with the empty allowlist. The empty case has 9 differing/missing parts;
the typed case has 10. Inline/shared strings, minimal styles, package structure and reference
generated metadata are reported differences, not normalized exceptions. The reference's
boolean type loss is deliberately not copied. Raw comparisons are retained under ignored
`artifacts/conversion/m2/`.

The M3 merge case has 10 differing/missing parts against the frozen reference and no raw,
payload or normalized equality. Its source and supplied XLSX renderings also differ: the
XLSX lacks the reference import's default header/footer, and default page/row spacing differs.
This failed visual check stays separate from merge structure and cell-content fidelity.
The comparison, source/target rendered pages and geometry qualification receipt are retained
under ignored `artifacts/conversion/m3-geometry/`. No visual normalization or tolerance waives
the mismatch. Physical/page styles remain open work.

This evidence covers a first typed-cell path. Ordinary styled workbooks, formula translation
and text-document conversion remain subsequent milestones. The existing Windows/Ubuntu CI
configuration has not run on a remote repository; Linux execution is not yet locally qualified.
