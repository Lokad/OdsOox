# Reference and fidelity policy

For development comparisons, record the pinned LibreOffice version, build,
executable and distribution hashes, OS, filter, locale, timezone, fonts and
settings. Keep original inputs, provenance, raw outputs, logs and hashes. Give
each run a private profile, output directory and timeout. Clean up its own process tree.

Verify the `xlsx:Calc Office Open XML` and `docx:Office Open XML Text` export filters against the
pinned build. Use `soffice.com` for Windows console runs. See the [filter list](https://help.libreoffice.org/latest/en-US/text/shared/guide/convertfilters.html)
and [startup arguments](https://help.libreoffice.org/latest/en-US/text/shared/guide/start_parameters.html).

## Report separate evidence levels

| Level | Required comparison |
| --- | --- |
| Raw bytes | ZIP hashes and first differences. Repeat the reference to measure nondeterminism. |
| Entry payloads | Names and exact uncompressed bytes. Report order, timestamps and compression separately. |
| Normalized package | Proven volatile generated metadata in the explicit allowlist. The allowlist is empty. |
| Semantic fidelity | Original content expectations checked through live OPC relationships, styles and bindings. |
| Editor and visual behavior | Editor operations or source and target renders in a pinned environment, with explicit tolerances. |

Validate source and target structure separately from semantics and rendering.
Record validators, versions and XSD or SDK disagreements. Preserve content when
resolving findings. Report changes in namespace spelling, attribute order,
relationship IDs, style indexes and string representation even if semantics match.

Check live dependencies beyond part presence, equal lengths and cached displays.
Require schema-valid mutations, including a changed binding with the original
part still present, to fail the relevant intent check. Keep source text and
whitespace, formulas and caches, date systems, units, formatting, geometry,
relationships, media and authored metadata outside normalization.

## Determinism and disagreements

Fixed inputs, options and runtime yield deterministic output with fixed ZIP
timestamps and stable ordering, independent of ambient locale and clock. Test
repeated and concurrent runs. Compare ZIP bytes and entry payloads across runtimes.

Resolve disagreements against the original document, standards and independent
expectations. Keep raw mismatches and explanations. Record missing evidence and
failed runs separately, including failures with inspectable output.
[ODF 1.4](https://docs.oasis-open.org/office/OpenDocument/v1.4/os/) ·
[ECMA-376](https://ecma-international.org/publications-and-standards/standards/ecma-376/)

The checkout's reference study (`tests/fixtures/REFERENCE.md`), schema audit
(`tests/fixtures/SOURCE-SCHEMA.md`) and feature evidence (`tests/fixtures/features/README.md`)
distinguish historical inputs, schema-valid variants and reference defects. See the
[spreadsheet](spreadsheets.md) and [document](documents.md) profiles for support and editor limits.
