# Capture lab (experimental)

Uses Microsoft's UWP PSA sample at pinned revision 652343e4980cc962fb099496125cf749aee51c71, fetched into a sibling folder with its original license. No third-party sources are copied into OCTRONIC's repository. The separate experimental identity is Octronic.PrintCaptureLab. The manifest registers a single non-file virtual printer, OCTRONIC Capture Lab, without OutputFileTypes; the capture adapter does not call GetTargetFileAsync or submit a physical job.

## Prepare
Run scripts/Prepare-PsaLab.ps1 from PowerShell. The default sibling folder must not exist. It only clones and modifies a lab source tree; it does not install anything.

Install Visual Studio 2022 with Universal Windows Platform development, C++ UWP v143 tools, Windows 11 SDK 10.0.26100.0 and any C++ prerequisites requested by the sample. Open the printed solution path, select Debug / x64 on an x64 host, restore packages, then deploy locally. Developer mode or signed package trust may be required by the Windows deployment policy. Do not disable certificate validation or protected printing settings. If deployment fails, capture its error rather than modifying the print system.

## Test
Open Notepad, type synthetic text and print to OCTRONIC Capture Lab. There should be no Save As prompt and no physical output. Execute scripts/Get-PsaCaptures.ps1 in the same Windows user session. Expect a ready capture with document bytes and print ticket. Repeat with Edge and PDF. Partial directories are not accepted. Existing OctronicPrint queue is left alone.

## Boundaries
Experimental source prepared, not compiled/deployed or validated in Windows. The lab stores PDL and XML ticket in per-user app LocalState, not the trusted service spool. 100 MiB per capture, no global quota or automatic retention yet; synthetic files only. No authorization, physical release, secure handoff, ACL enforcement, document analysis, or central service connection in this lab. Captured means stored, not printed or priced. Remove test captures and uninstall the lab after testing; app removal may delete its LocalState. Do not commit captured documents or machine-specific inventory.
