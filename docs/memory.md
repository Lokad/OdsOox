# Streams, diagnostics and memory ownership

Both converters take explicit options, a borrowed `IMemoryBudget`, a borrowed
`IConversionDiagnosticSink` and a `CancellationToken`. Independent conversions share no mutable
converter state. The caller must serialize access to any shared streams or diagnostic storage.

## Streams and outcomes

Input is readable and starts at the document beginning. Seekable input must be positioned at zero.
By default, non-seekable input fails with `UnsupportedInput` before reads or admission. Both option
types accept an explicit `NonSeekableInputHandling.Buffer` second argument: the converter reads to
EOF into owned, admitted segments and keeps them through finalization/cleanup. Seekable input uses
the direct path under either policy. Buffering requires allowance for the whole source and working
storage; refusal fails immediately. The caller supplies a fresh non-seekable source after failure.
Output is writable and initially empty. A seekable output has position and length zero;
a non-seekable output starts at a fresh destination. Input and output are distinct streams.

Both streams remain open; input position changes. Completion includes every part, the ZIP
central directory and output flushing. Output is not transactional: discard it after failure
or cancellation. Caller-owned storage, including output `MemoryStream` growth, belongs to the host.
Short reads preserve encoded image and output package bytes; they do not multiply XML lookahead
admission. The next read window is admitted before I/O and unused capacity stays available for it.

| Outcome | Result |
| --- | --- |
| Invalid arguments | Standard argument exceptions |
| Invalid ZIP/XML, identities or values | `ConversionException` with `InvalidInput` |
| Unsupported capability/version/encryption or format bound | `ConversionException` with `UnsupportedInput` |
| Unsupported content in strict mode | `ConversionException` with `UnsupportedContent` |
| Permitted omission in lossy mode | Warning; conversion may continue |
| Refused admission | `ConversionException` with `ResourceLimit`; diagnostic `MemoryRefused` |
| Cancellation | `OperationCanceledException` |
| Caller stream failure | Original `IOException` family |
| Actual allocation failure | `OutOfMemoryException` |

The sink receives an error before a conversion exception. Diagnostics contain bounded messages,
stable codes and source part/sheet/cell locations where available. ODT diagnostics have no sheet
or cell coordinates. The sink owns retained messages; a sink exception stops conversion.
Unmapped XML attributes and style/layout groups carry expanded source names independently of
prefixes; long names are visibly truncated, and namespace line breaks are escaped.
Unmapped application settings identify each skipped scalar or outer registry by its bounded
`config:name`; scalar values stay out of diagnostics. A skipped registry receives one diagnostic
for its whole subtree.

## Host adapter contract

Implement `IMemoryBudget`, `IMemoryScope` and `IMemoryReservation` from the library namespace.
The library supplies contracts, not a host governor. The development package consumer contains
an unbounded example adapter; it is not production admission control.

- Scopes share a root allowance and reserve nothing on creation. Admission is immediate and
  thread-safe. Zero is valid; negative byte counts throw `ArgumentOutOfRangeException`.
- Refusal returns false/null, or leaves an existing reservation unchanged. Conversion fails
  immediately: no waiting, retrying, spilling, eviction or algorithm switch follows refusal.
- Dispose only conversion-owned scopes/reservations. Scope disposal is idempotent, non-throwing,
  refunds the subtree and invalidates descendants. `Bytes` becomes zero after reservation or
  ancestor disposal; further admission/resizing throws `ObjectDisposedException`.
- Serialize subtree disposal with operations, and reservation resizing with disposal. Do not
  mutate/dispose a conversion’s resources or ancestor scopes while it runs.
- Disposal refunds accounting; it does not cancel work or prove a buffer is unused. Await all
  borrowers, I/O and cleanup before releasing storage. Refund unused admission if allocation fails.

## What the library admits

Reserve estimates before major allocations. Include retained capacity, growth overlap and
substantial temporary copies. Coarse owners cover these live working sets:

| Owner | Storage and lifetime |
| --- | --- |
| Conversion/package | ZIP indexes, styles/font hints/language tags/tab sets, theme palettes, settings/views in either family, source inventory, names, media identities and output-part metadata through final serialization |
| Optional input buffering | Source segments, index capacity/growth overlap and pending reads through finalization/cleanup; caller streams remain borrowed |
| XML part | Input lookahead/name tables and output buffers; grown reader capacity remains charged until disposal |
| Spreadsheet row/sheet | Current cell text/runs; sheet geometry, links, pictures, vector shapes, chart models, retained labels, notes and control ranges through their awaited writes |
| Document content | Bounded paragraph buffers, span/section/table frames, the current equation, repeat snapshots, distinct deleted bodies and up to two pending rows per active collapsed-border table through their awaited writes/replays |
| Document indexes/plans | Numbering, bookmarks, layouts, stories, notes/comments, revision attribution/membership/paragraph marks, fields/variables and TOC positions through their final use |
| Properties, either family | Authored values, statistics and compiled property-field instructions through awaited property-part writes |
| Images | Fixed encoded-byte copy/validation scratch, an admitted XML window for SVG and retained placement metadata; no decoded pixel buffer or SVG payload snapshot |
| Document fonts | Admitted SFNT directory/name/character-map windows and family/variant bindings; font bytes stream through validation and copying without a retained payload |

Ordinary processed rows/paragraphs do not accumulate history. Retained definitions, distinct
identities, actual bindings and required numbering/layout segments remain live as needed.
Repeated content can share bodies or replay admitted source snapshots; each native occurrence
keeps its required identity. Pooling/caching does not end ownership while capacity is retained.

These are simultaneous storage estimates, not exact RAM or total allocation measurements.
Small objects can remain uninstrumented when minor in aggregate; roughly 20% unaccounted memory
is a design allowance, not a measured coverage guarantee. No fuel counter, processed-byte quota
or cumulative allocation limit belongs in this API. Format bounds and checked arithmetic still apply.

See the [spreadsheet](spreadsheets.md) and [document](documents.md) profiles for representation
limits. Cleanup must permit the same borrowed allowance to serve a later conversion.
