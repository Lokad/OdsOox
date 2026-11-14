# Cooperative memory ownership

The host implements IMemoryBudget, IMemoryScope and IMemoryReservation in the Lokad.OdsOox
namespace through a lightweight adapter. The library does not implement or import a host
governor. The initial spreadsheet converter accounts for ZIP/index storage, XML lookahead/
names, output XML buffers, sheet metadata and row storage. See the
[spreadsheet ownership/admission profile](spreadsheets.md) for its current scope and limits.
The [document profile](documents.md) describes the ODT style table, bounded paragraph buffers
and nested span storage, table grids/merges, governed repeat snapshots and bookmark/relationship
indexes, using the same
borrowed contracts and package/XML infrastructure.

Scopes share one root allowance and reserve nothing on creation. Reserve estimated live
capacity before a major allocation; release the reservation when that storage is no longer
owned. Count overlap during growth, retained capacity and substantial temporary copies.
Use coarse conversion, part, table and buffer owners. Small objects and short-lived metadata
can remain uninstrumented when minor in aggregate; roughly 20% unaccounted memory is an
intentional design allowance, not a required measured coverage percentage.

Admission is immediate and thread-safe. Zero is valid; negative bytes throw
ArgumentOutOfRangeException. Refusal returns false/null or leaves a resized reservation
unchanged. Refusal fails the conversion with a distinct resource-limit error: do not wait,
retry, spill, evict, change algorithms or switch to streaming in response. Streaming is an
ordinary design choice made before execution, not a recovery policy after refused admission.

The supplied budget is borrowed. Dispose only owned scopes/reservations. Scope disposal is
idempotent and non-throwing, refunds the subtree and invalidates descendants. Reservation Bytes
becomes zero after disposal of itself or an ancestor; further admission/resizing throws
ObjectDisposedException. Serialize disposal with subtree operations, and resizing with disposal.
Disposal refunds accounting; it does not cancel work, dispose buffers or establish I/O completion.

Await all borrowers, writes and cleanup before releasing storage. Cancellation requests stopping;
it is not proof a buffer is unused. Cancellation, refused admission, malformed input and actual
OutOfMemoryException are distinct outcomes. A failed allocation refunds its unused admission.
Returned diagnostics or results need an owner that survives the execution, established before
allocation. No reparenting, transfer-to-GC mechanism or reference-graph accounting is required.

Conversion owns its internal tables, XML/ZIP buffers and copied data. Caller streams and their
existing storage remain caller-owned; do not double-charge them. A caller-owned MemoryStream may
grow during output and the host governs that storage. Document this boundary; a streaming API
does not by itself govern the caller's sink. Charges retained by pooling/caching remain live.

No instruction fuel, processed-byte quota or cumulative allocation limit belongs in this API.
Cooperative cancellation handles stopping. File-format bounds and checked arithmetic remain
correctness requirements. A refusal or canceled operation can leave partial output; callers
discard that output. Scope cleanup must allow a later conversion to use the shared allowance.

Embedded image payloads in both document families stream through shared, fixed admitted scratch
before content XML is opened.
Encoded-container metadata uses bounded state; pixels are never decoded or allocated. Retained
asset identities and each live drawing/alternative-text frame have separate coarse reservations.
A deferred frame remains charged until its awaited write and disposal finish, including during
cancellation; source image length and repeated placement count are not cumulative allowances.

Spreadsheet picture frames use temporary metadata/attribute scratch and a coarse sheet owner
for actual placements, source metadata and used media identities. Repeated cells share media
bytes and metadata but receive separate native drawing IDs and coordinates. Capacity admission
covers list/hash growth and copy overlap. Ordinary rows retain no drawing history. Pictures and
their references stay owned through awaited drawing and relationship writes; the package media
index remains owned through content-type output. No encoded raster is decoded into pixels.

Spreadsheet cell notes use one retained sheet owner for actual bodies, rich runs, authors,
bindings and repeated placements. A temporary ordinary text buffer supplies the existing bounded
ODF whitespace/span parser; the sheet admits retained values before that scratch is released.
Author builders admit growth and copy overlap. Repeated placements share bodies and font runs.
The owner survives awaited comment, VML and relationship writes, including cancellation during
outstanding I/O. Ordinary rows retain no processed note history.

Headings reuse the native list-pattern/instance owners, with nine document counter slots and a
coarse cache of selected formats. Sequential headings reuse their pattern and numbering instance;
restarts/format changes may retain additional native segments. Heading state remains owned through
numbering-part I/O. No reservation or cumulative quota is attached to a processed paragraph.

Document page/master/section style tables and actual layout boundaries use coarse retained
owners. Column builders admit growth and retained-copy overlap before releasing scratch.
A streaming source pass plans boundaries without retaining document text or every paragraph.
Sequential ordinary paragraphs reuse that state. Nested section frames retain admitted capacity
and yield across recursive boundaries; all output I/O completes before their owners are refunded.

Header/footer definitions retain only source positions, identities and layout metadata. A later
streaming styles.xml pass uses the ordinary content writer; it does not snapshot complete stories.
Part-local hyperlink/image sets have coarse retained reservations. Input XML and output part
buffers remain owned across every awaited story write, including cancellation. A large header
paragraph does not accumulate live text storage or consume a cumulative processing allowance.

Notes retain source positions, native IDs, custom marks and numbering settings under one coarse
owner. Ordinary bodies stream in later content.xml passes. Expanded repeated notes replay one
admitted snapshot at a time, including original list/note positions; growth accounts for overlap.
Note-local relationships share the existing retained navigation owner. All XML and output I/O
finishes before those owners are refunded, including cancellation during a held note-part write.

Page/cross-reference field caches stream through the existing bounded paragraph buffer; complete
display strings are not retained. Note-source/required-target indexes share the navigation owner,
and deterministic target sorting admits temporary storage before allocation. Native instructions
contain only mapped operators/switches and bounded prepared bookmark names. Source XML, field
result buffers and indexes remain owned across awaited writes and are refunded after completion.

Temporal data styles share one coarse retained owner for scoped names, compiled date/time
pictures and language/color metadata. Per-style scratch admits component/literal builders and
copy overlap before growth. Instructions are written from retained strings without concatenating
a full temporary copy. Field caches continue to stream through the bounded paragraph buffer.
All style and XML storage remains owned through awaited body/story I/O and cancellation cleanup;
processed fields and cached characters do not consume a cumulative allowance.

Spreadsheet print stories retain bounded native command strings under the print-definition
owner. Per-story scratch owns the builder, temporary font commands and live nested span frames;
growth admits frame/copy overlap before allocation. Raw source characters stream in admitted
XML chunks. Sequential empty spans and whitespace do not retain processed history. The 255-character
native bound is a file-format limit, not a cumulative processing quota. Print definitions remain
owned through all awaited worksheet output and cancellation cleanup.

Document metadata has one conversion-local retained owner for property names/values, native
custom-property identities, keyword members and compiled field instructions. Per-property
scratch admits builder/copy overlap before allocation; keywords retain individual members and
write the native delimiter without repeated concatenation. Repeated fields reuse prepared
names/instructions, so processed occurrences do not accumulate reservations. Metadata value
storage scales with actual retained metadata; ordinary body caches continue to stream. Property
values and output buffers remain owned through awaited property-part writes and cancellation.

Variable declarations, static user values and named sequence destinations share one retained
conversion-local owner. Temporary decoding and native-name preparation admit builder/copy and
index overlap before allocation. Simple assignments replace one current name per declaration;
generated occurrence names use a monotonic identity counter without retaining every processed
assignment. This counter is identity state, not a processing allowance. Cached gets and explicit-
value setter displays stream; only a setter whose literal value is its character content needs
an admitted temporary string. All retained values and field/output buffers stay owned through
awaited settings/story I/O, including cancellation, and are refunded after completion.
Repeated row/cell snapshots admit formula-prefix scratch before copying inherited namespace
bindings used in attribute values; scratch remains owned until the namespace write finishes.

Spreadsheet print definitions and prepared master-page layouts have one coarse retained owner.
Property parsing admits attribute-derived scratch before splitting options or preparing dimensions.
Print-area parsing admits token/builder/copy overlap and retains completed expressions in the
sheet index before releasing scratch. These owners remain live through worksheet and workbook
writes, including cancellation during held I/O. Sequential ordinary rows reuse the layout;
processed rows and cells do not accumulate print reservations.

Spreadsheet view settings use one retained owner for workbook views, sheet-name indexes and
bounded scalar metadata. Scalar text admits builder/growth/copy overlap before allocation;
retained sheet names and active-sheet identities are admitted before scratch is released.
The index survives worksheet and workbook output, including cancellation during outstanding
I/O. Views are matched once per sheet; sequential ordinary rows reuse the same state.

Spreadsheet validation definitions retain literal operands, messages and identities under one
conversion owner. Bounded parsing/message scratch admits temporary text and retained-copy
overlap before release. Each sheet retains only actual binding rectangles and a joining index;
ordinary rows and adjacent repeated validations do not accumulate processed history. Growth
admits list/dictionary capacity and copy overlap. Definitions and bindings survive all awaited
worksheet writes, including held I/O after cancellation, before reservations are refunded.

Literal validation lists use that definition owner for decoded strings, entry arrays and actual
helper range plans. Two-pass parsing admits retained storage and decoding/copy overlap before
allocation. Repeated bindings borrow the same list; helper data and native names stay owned
through awaited final worksheet/workbook writes. Helper-like worksheet identities referenced by
formulas, names and hyperlinks have a distinct-name index under the sheet owner. This prevents
an auxiliary sheet from binding an originally missing target. Capacity and string overlap are
admitted; repeated references retain no processed-cell history. No extra source pass or live
package-reader reopening is needed.

Live validation sources reuse the formula owner's bounded parser/reference scratch. The
validation owner retains only actual source expressions, native alias identities and lookup
bases, admitting strings, list growth and copy overlap before retention. Source cells remain
in their original streamed worksheets. The existing sheet-name owner indexes native scopes;
distinct required bases stay under the formula owner and are checked before literal helpers
are added. Aliases survive awaited worksheet/workbook I/O and cancellation cleanup alongside
the ordinary validation definitions and bindings.

Source areas with an omitted validation base retain their bounded authored text until the first
source worksheet is known. They compile once through the same admitted reference scratch, without
an extra source pass. The retained compiled expression is admitted before releasing the authored
area; the validation owner's capacity remains live through awaited native-name output.

Spreadsheet database ranges use a conversion-local planning owner for actual range identities,
compiled criteria and sheet matching. One preliminary XML pass skips table bodies without
retaining rows. An iterative predicate builder admits authored terms/set entries, logical frames
and merge/copy overlap, then releases that temporary graph after the retained plan is admitted.
Omitted criteria do not remain charged through worksheet I/O. Retained string capacity includes
wildcard and ST_Xstring escape scratch/copies. Plans survive awaited worksheet and workbook-name
writes, including outstanding I/O after cancellation; processed rows do not accumulate history.

Spreadsheet named references share the formula owner's admitted token/frame/output scratch and
retained definitions. Generated native references remain bounded by target formula limits;
growth and retained-copy overlap are included in the coarse reservation. Required base-sheet
identities have a distinct-name index admitted before insertion and are validated against source
worksheets before validation helpers are prepared. Repeated base text retains one identity.
Definitions and indexes survive awaited final workbook I/O, including cancellation during an
outstanding write; the borrowed root remains available for later or concurrent conversions.

Document TOCs retain only actual index identities, compact native instructions and two saved
paragraph endpoints under a conversion-local owner. The preliminary pass runs only when the
content/style scan found an index. Its iterative frames admit capacity before growth. Saved
titles/entries stream through the ordinary paragraph writer, with no retained paragraph history.
Plans and source/output buffers remain owned across awaited I/O and cancellation cleanup.

Spreadsheet conditional styles retain source identities, ordered literal rules and shared
differential formats under one conversion-local owner. Source bindings retain declared properties
and conditional identity separately from native formats, so equal standalone XFs cannot erase
different predicates or turn absent properties into explicit resets. Effective-format combinations
share the ordinary style owner. Sheet owners retain actual binding rectangles, joining indexes
and reusable row plans for predicates whose formatting depends on the fixed column bases.
Consecutive rows reuse those ranges and plans; ordinary base-independent predicates need no plan.
Explicit cells and row/column defaults use native priorities without constructing a worksheet
grid. Attribute parsing admits temporary/copy overlap before retaining operands. Definitions
and formats survive awaited style-part I/O; sheet bindings and plans survive their awaited rule
output. Held style/worksheet writes, cancellation and refusal checks include both owners.

Document table-cell property combinations share the existing table-style owner. Cache keys
borrow immutable declared parent patches already retained by that owner; they do not copy XML
attribute names into a per-cell history. Row/column declarations borrow those same patches
instead of retaining attribute strings after parsing. Actual combinations admit result copies and index
growth/overlap before allocation. Repeated/implicit cells and subsequent rows reuse those
combinations. The owner remains live through all awaited document/style/story writes.
