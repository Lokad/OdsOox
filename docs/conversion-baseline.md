# Reference and fidelity policy

Use pinned LibreOffice for development comparisons. Record its version and build, executable and
distribution hashes, OS, filter, locale, timezone, fonts and settings. Keep original inputs,
provenance, raw outputs, logs and hashes. Use separate temporary profiles and output directories,
set timeouts and clean up only the process tree created by the run.

Verify the `xlsx:Calc Office Open XML` and `docx:Office Open XML Text` export filters against the
pinned build. Use `soffice.com` for Windows console runs. See the [filter list](https://help.libreoffice.org/latest/en-US/text/shared/guide/convertfilters.html)
and [startup arguments](https://help.libreoffice.org/latest/en-US/text/shared/guide/start_parameters.html).

## Report separate evidence levels

| Level | Required comparison |
| --- | --- |
| Raw bytes | Whole ZIP hashes and first differences. Repeat the reference to measure its nondeterminism. |
| Entry payloads | Entry identities and exact uncompressed bytes. Report ZIP order, timestamps and compression separately. |
| Normalized package | Only explicitly allowlisted, proven volatile generated metadata. The allowlist is empty. |
| Semantic fidelity | Independent expectations from the original content, checked through live OPC relationships, styles and bindings. |
| Editor and visual behavior | Editor operations or rendered source and target pages in a pinned environment, with explicit tolerances. |

Check source and target structure independently of semantics and rendering. Record validators,
versions and any XSD versus SDK disagreement. Preserve content when resolving validation findings.

Report package differences even when semantics match. Namespace spelling, attribute order,
relationship IDs, style indexes and shared or inline strings are representation differences.
Confirm live dependencies beyond part presence, equal lengths and matching cached displays.

Never normalize away source text or whitespace, formulas or caches, date systems, units, formatting,
geometry, relationships, media or authored metadata. A schema-valid mutation must fail the relevant
intent check, including a binding change that leaves the old destination part intact.

## Determinism and disagreements

Fixed inputs, options and runtime must yield deterministic output with fixed ZIP timestamps,
stable ordering and independence from the ambient locale and clock. Test repeated and concurrent
conversion. Compare compressed bytes and uncompressed payloads separately across runtimes.

Resolve disagreements against the original document, the format standards and independent
expectations. Keep raw mismatches and their explanations. Record missing evidence as unavailable
and failed processes as failed even when their outputs can be inspected.
[ODF 1.4](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/) ·
[ECMA-376](https://ecma-international.org/publications-and-standards/standards/ecma-376/)

The checkout's reference study (`tests/fixtures/REFERENCE.md`), schema audit
(`tests/fixtures/SOURCE-SCHEMA.md`) and feature evidence (`tests/fixtures/features/README.md`)
distinguish historical inputs, schema-valid variants and reference defects. See the
[spreadsheet](spreadsheets.md) and [document](documents.md) profiles for support and editor limits.
