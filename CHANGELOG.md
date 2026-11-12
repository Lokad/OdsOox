# Changelog

## 0.1.0-dev — unreleased

- Initial .NET 10/.NET 11 build, test, local NuGet and CI scaffolding.
- Library-local cooperative memory contracts.
- Original ODF 1.3 fixtures, pinned LibreOffice 26.8.2.2 reference evidence, package comparisons,
  independent schema/content checks and selected rendered source/target evidence.
- Initial governed ODS → XLSX stream conversion: typed cells, sparse repeats, explicit strict/
  lossy diagnostics, deterministic output, ownership/cancellation/refusal tests and installed
  package conversion. Source style/formula support and ODT → DOCX remain pending.
- Rectangular merges with covered-cell values, repeated horizontal merges, hidden rows/columns
  and contiguous print titles. Merge topology and new memory/cancellation boundaries are tested;
  physical/page styles and visual parity remain pending.
- Reference byte parity and broader fidelity qualification are pending.
