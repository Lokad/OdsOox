# Streams, diagnostics and memory ownership

Both converters take explicit options and a `CancellationToken` and borrow an
`IMemoryBudget` and an `IConversionDiagnosticSink`. Independent conversions share no mutable
converter state. Callers must serialize access to shared streams and diagnostic storage.

## Streams and outcomes

Both converters read ODF 1.2–1.4 in single-disk ZIP32 with UTF-8 part names and
stored or deflate compression. The first entry is the stored mimetype without a
local extra field. The reader checks identities, paths, headers, manifest
references, XML and consumed CRCs. Encryption, ZIP64, DTDs and external entities
fail. Nonempty script and event registries require loss permission.

Input must be readable from the document beginning. Seekable input starts at zero and takes the
direct path. Non-seekable input defaults to `UnsupportedInput` before reads or admission. Pass
`NonSeekableInputHandling.Buffer` as the second options argument to read to EOF into admitted
segments. Budget for the full source plus working storage. The converter keeps the segments
through cleanup. Supply a fresh non-seekable source after failure.

Output must be a distinct writable stream. Seekable output starts with zero position and length.
Non-seekable output needs a fresh destination. Both streams stay open and input position changes.
Completion writes every part and the ZIP central directory and flushes output. Discard failed
or canceled output. The host accounts for caller-owned storage, including output `MemoryStream` growth.

Short reads preserve encoded image and package bytes. XML lookahead charges window capacity
independently of read count. It admits the next window before I/O and reuses unused capacity.

| Outcome | Result |
| --- | --- |
| Invalid arguments | Standard argument exceptions |
| Invalid ZIP/XML, identities or values | `ConversionException` with `InvalidInput` |
| Unsupported capability/version/encryption or format bound | `ConversionException` with `UnsupportedInput` |
| Unsupported content in strict mode | `ConversionException` with `UnsupportedContent` |
| Permitted omission in lossy mode | Warning. Conversion may continue. |
| Refused admission | `ConversionException` with `ResourceLimit` and diagnostic `MemoryRefused` |
| Cancellation | `OperationCanceledException` |
| Caller stream failure | Original `IOException` family |
| Actual allocation failure | `OutOfMemoryException` |

The sink receives an error before `ConversionException`, owns any retained messages and can stop
conversion by throwing. Diagnostics use stable codes, bounded messages and available source
part, sheet and cell locations. ODT diagnostics omit sheet and cell coordinates. Unmapped XML
attributes and style/layout groups use expanded names, with visible truncation and escaped
namespace line breaks. Settings diagnostics identify the skipped scalar or whole registry by
bounded `config:name` and omit scalar values.

## Host adapter contract

The host implements `IMemoryBudget`, `IMemoryScope` and `IMemoryReservation` and sets its own
admission policy. The package consumer adapter is an unbounded development example.

- Scopes share a root allowance and start empty. Admission is immediate and thread-safe.
  Zero is valid. Negative byte counts throw `ArgumentOutOfRangeException`.
- On refusal, `TryReserve` returns false and null. `TryResize` returns false and leaves the
  charge unchanged. Conversion fails immediately without waiting, retrying, spilling, eviction
  or switching algorithms.
- The converter disposes its own scopes and reservations and leaves the borrowed budget open.
  Disposal is idempotent and non-throwing. Scope disposal refunds its subtree and invalidates
  descendants. `Bytes` becomes zero after reservation or ancestor disposal. Further admission or
  resizing on disposed owners throws `ObjectDisposedException`.
- Serialize disposal with subtree operations and reservation resizing. Keep conversion resources
  and ancestor scopes intact during the run. Cancel cooperatively via the token. Await borrowers,
  I/O and cleanup before releasing storage. Refund unused admission if allocation fails.

## What the library admits

Admit major allocations in advance, including retained capacity, growth overlap and substantial
temporary copies.

| Owner | Storage and lifetime |
| --- | --- |
| Conversion/package | ZIP indexes, styles/font hints/language tags/tab sets, themes, settings/views, source inventory, names, media identities and output-part metadata through final serialization |
| Optional input buffering | Source segments, index capacity and growth overlap, and pending reads through cleanup |
| XML part | Input lookahead, name tables and output buffers. Grown reader capacity stays charged until disposal. |
| Spreadsheet row/sheet | Current cell text/runs. Sheet geometry, links, pictures, vector shapes, chart models, retained labels, notes and control ranges through awaited writes. |
| Document content | Bounded paragraph buffers, span/section/table frames, the current equation, repeat snapshots, distinct deleted bodies and up to two pending rows per active collapsed-border table through their awaited writes/replays |
| Document indexes/plans | Numbering, bookmarks, layouts, stories, notes/comments, revision attribution, membership and paragraph marks, fields/variables and TOC positions through final use. Tracked row planning uses a 63-cell scan buffer and retains candidate row positions and cell revision bindings. |
| Properties, either family | Authored values, statistics and compiled property-field instructions through awaited property-part writes |
| Images | Fixed encoded-byte copy/validation scratch, an SVG XML window and retained placement metadata. Decoded pixels and full SVG payloads remain unbuffered. |
| Document fonts | SFNT directory/name/character-map windows and family/variant bindings. Font payloads stream through validation and copying. |

Ordinary rows and paragraphs reuse working storage. Definitions, distinct identities, bindings
and required numbering/layout segments stay live as needed. Repeats can share bodies or replay
admitted snapshots while keeping each native occurrence's required identity. Pooled and cached
capacity remains charged while retained.

Admission estimates simultaneous live storage. Small objects may remain uninstrumented when minor
in aggregate. The rough 20% allowance for unaccounted memory is a design estimate. The API omits
fuel counters, processed-byte quotas and cumulative allocation limits. Format bounds and checked
arithmetic still apply. Cleanup makes the borrowed allowance available for later conversions.

See the representation limits in the [spreadsheet](spreadsheets.md) and [document](documents.md) profiles.
