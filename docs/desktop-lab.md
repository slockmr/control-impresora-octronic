# Desktop capture review lab

Run on Windows using .NET 10 SDK:
```powershell
dotnet run --project src/Octronic.Desktop
```
Use the same Windows account as Octronic.IppLab. The existing capture directory is read-only from this UI. Refresh manually, select a PDF and inspect pages. Verify copies, paper and color manually before calculating an illustrative quote. PDF rendering uses Windows.Data.Pdf; 50-page / 100 MiB limit. JPEG and PWG raster captures are listed but not analyzed. Hash check detects corruption, not malicious modification. Rendered pixel coverage is an approximate non-white area; color threshold is experimental and needs calibration. The fixed and coverage tariffs are sample values only. A quote is not persisted and does not authorize physical output. No customer documents until secured storage, service authentication, persistence, retention and release are implemented. Windows print queue Complete means accepted by virtual endpoint, not printed on paper.

This WPF lab has not yet been compiled or tested on Windows. No changes to existing physical printer configuration or IPP capture adapter.
