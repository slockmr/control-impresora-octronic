# OCTRONIC Print Control

Sistema de control de impresión Windows 11 para una PC o una red local. El modelo de impresora física no es requisito de diseño: se utilizarán las colas y los controladores compatibles instalados en el host.

## Estado
MVP de dominio (fase 0/1): cotización por página, autorización manual, cancelación, y despacho mediante un contrato que falla de forma segura. Sin captura virtual, bloqueo del spooler, persistencia, autenticación, UI ni despacho físico implementados todavía. No apto para producción.

## Ejecutar pruebas
Instalar SDK .NET 10 y ejecutar:
```powershell
dotnet run --project tests/Octronic.Core.Tests
```

Inventario no destructivo en un host Windows:
```powershell
powershell -NoProfile -File scripts/Get-PrintInventory.ps1
```

Documentación: [arquitectura](docs/architecture.md), [criterios de aceptación](docs/acceptance.md).

No subir documentos de clientes, credenciales ni inventarios reales al repositorio.
