# Criterios de aceptación y fases

## Fase 0 — núcleo
- Tarifas fijas y bandas por página; copias, modo de color, límites y papel.
- No despacho sin aprobación, sin destino permitido, tras cancelación o tras despacho previo.
- Registrar estados, distinguir envío al spooler de impresión física.
- Pruebas automáticas en Windows. Pendiente verificar ejecución de CI.

## Fase 1 — captura (pendiente)
- Instalar impresora OCTRONIC en Windows 11 compatible.
- Ctrl+P en Word, Chrome, Edge, PDF, imágenes: aparece un trabajo capturado íntegro y ninguna hoja física.
- Captura local y desde segunda PC; validar ticket, copias, páginas, orientación y tamaño.
- Persistencia incluso si se reinicia el host; fallo de captura no imprime.

## Fase 2 — bloqueo y despacho (pendiente)
- Usuario estándar no puede imprimir directamente a las colas físicas por nombre, conexión compartida o IP.
- Sólo identidad del servicio puede enviar a cola física permitida.
- Al detener OCTRONIC, ninguna impresión directa funciona desde equipos administrados.
- Aprobación manual imprime una sola vez; cancelación imprime cero veces.
- Probar pérdida de red, reinicios, impresora sin papel, atasco, duplicados y recuperación de ACL.
- No afirmar cierre ante administradores o dispositivos externos no controlados.

## Fases siguientes
Persistencia y autenticación antes de habilitar despacho real; análisis PDF/XPS y vista previa; panel WPF; caja y reportes; instalador firmado y piloto con varios drivers. No pasar a producción hasta aprobar pruebas físicas.
