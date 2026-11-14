# Reference and fidelity policy

Use pinned LibreOffice as the development reference for both converters. Record its exact
version/build, executable/distribution hashes, OS, export filter, locale, timezone, fonts and
settings. Retain original inputs, provenance, raw outputs, logs and hashes. Use separate temporary
profiles/output directories, timeouts and cleanup restricted to the process tree created by the run.
The runtime never invokes LibreOffice.

Explicit export filters are `xlsx:Calc Office Open XML` and `docx:Office Open XML Text`; verify
them against the selected build. Use `soffice.com` for Windows console runs. See the official
[filter list](https://help.libreoffice.org/latest/en-US/text/shared/guide/convertfilters.html)
and [startup arguments](https://help.libreoffice.org/latest/en-US/text/shared/guide/start_parameters.html).

## Report separate evidence levels

| Level | Required comparison |
| --- | --- |
| Raw bytes | Whole ZIP hashes and first differences; repeat the reference to measure its own nondeterminism |
| Entry payloads | Entry identities and exact uncompressed bytes; report ZIP order/timestamps/compression separately |
| Normalized package | Only explicitly allowlisted, proven volatile generated metadata; the current allowlist is empty |
| Semantic fidelity | Independent original-content expectations resolved through the live OPC relationships, styles and bindings |
| Editor/visual behavior | Actual editor operations or rendered source/target pages with pinned environment and explicit tolerances |

Schema validity is an additional structural check, not proof of source validity, semantic fidelity
or visual equality. Report validator/version and any XSD versus SDK disagreement. Never remove
content to make a validator pass.

Namespace spelling, attribute order, relationship IDs, style indexes and shared/inline strings
are representation differences, not volatile metadata. Report package mismatches even when an
independent semantic reader proves equivalent meaning. Present-but-unused canonical parts,
equal lengths or matching cached displays do not prove that live dependencies are correct.

Never normalize away source text/whitespace, formulas/caches, date systems, units, formatting,
geometry, relationships, media or authored metadata. Schema-valid mutations must fail the
relevant intent check, including changes to bindings with the old part left intact.

## Determinism and disagreements

Fixed input/options/runtime must give deterministic output: fixed ZIP timestamps, stable ordering
and no ambient locale or clock. Test repeated and concurrent conversion. Measure cross-runtime
compressed bytes separately from uncompressed payload equality.

LibreOffice is a reference, not authority to reproduce a confirmed defect. Resolve disagreements
against the original document, [ODF](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/),
[ECMA-376](https://ecma-international.org/publications-and-standards/standards/ecma-376/)
and independent expectations. Keep the raw mismatch and its explanation. Missing reference,
render or editor evidence is unavailable evidence. A failed process remains failed even if it
leaves an inspectable output.

The source checkout contains the frozen study (`tests/fixtures/REFERENCE.md`), source-schema
audit (`tests/fixtures/SOURCE-SCHEMA.md`) and feature evidence (`tests/fixtures/features/README.md`).
These development materials are not packaged; they distinguish historical compatibility inputs,
schema-valid variants and observed reference defects. Current conversion scope lives in
the [spreadsheet](spreadsheets.md) and [document](documents.md) profiles. Reference package and
rendering differences remain; content checks do not establish universal Office parity.
