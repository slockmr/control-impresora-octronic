# IPP capture experiment

PSA registration was not verified on Windows 11 build 26200 even though the package and virtual print driver were installed. Keep that experiment separate. Try the inbox Microsoft IPP Class Driver with a loopback-only .NET 10 server.

Start: dotnet run --project src/Octronic.IppLab
In another terminal: Add-Printer -IppURL "http://127.0.0.1:8631/ipp/print"
Inspect Get-Printer. Print only synthetic content to OCTRONIC IPP Lab if Windows creates it.
Inspect %LOCALAPPDATA%\Octronic\IppLab\Captures for .ready directories. No physical output exists in this adapter.

Limitations: experimental IPP subset, not IPP Everywhere certified. No guaranteed Windows driver compatibility, TLS, authentication, discovery, media collections, persisted job state, analysis, authorization integration or forwarding. Job metadata is untrusted client input. Capture only recognizes file signatures; they do not establish validity. Maximum 100 MiB per document, 100 jobs per process; no aggregate quota across restarts, clean test artifacts manually. Never expose this server to LAN or use customer data. Stop with Ctrl+C. Remove only the newly installed lab queue if desired. Existing printers and PSA are unaffected. If Windows rejects discovery, collect the exact Add-Printer error and server operation log. Do not open firewall or disable security.

References: https://datatracker.ietf.org/doc/html/rfc8010 and https://datatracker.ietf.org/doc/html/rfc8011 and https://pwg.org/ipp/ippguide.html.
