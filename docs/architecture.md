# Arquitectura y límites de seguridad

## Requisitos confirmados
- Windows 11, operación local y red LAN, autorización manual obligatoria.
- Tarifas fijas o por cobertura, por página y copias; configuración por papel/cola.
- Independencia de marca/modelo: colas administradas por Windows con drivers instalados. No se promete compatibilidad con todas las funciones de todos los drivers.
- Sin acceso directo de usuarios normales a colas físicas administradas. El sistema falla cerrado si está fuera de servicio.

## Diseño objetivo
Aplicación Windows -> impresora virtual OCTRONIC instalada en cada equipo -> captura PDF/XPS y ticket de impresión -> almacenamiento privado del host -> análisis y cotización -> autorización por operador autenticado -> servicio con identidad dedicada -> cola física.
Local: el mismo PC aloja servicio y aplicación. LAN: agentes de captura envían trabajos a host central con autenticación por dispositivo y TLS; sólo el host posee acceso físico. No compartir colas físicas a clientes.

### Captura
Probar Print Support App v4 Virtual Printer Workflow en Windows 11 24H2/build 26100 o posterior. Empaquetado MSIX y SDK compatible. En builds anteriores la captura necesita otro mecanismo; no afirmar soporte hasta probarlo. Enviar datos al servicio antes de completar el trabajo virtual. No usar una cola física pausada como barrera: existe una carrera entre envío y pausa. No reenviar PDL RAW entre drivers arbitrarios: renderizar y emitir con el driver de destino, validar tamaños, resolución, copias y dúplex. Evitar duplicar copias si ya vienen expandidas en el PDL.

### Bloqueo real
Inventariar colas y permisos antes de instalar. Hacer respaldo de ACL y configuración; aprovisionar cuenta de servicio dedicada con permiso Print en las colas físicas y retirar acceso de impresión de grupos ordinarios, conservando administración de emergencia. No usar un DENY indiscriminado que afecte a la cuenta de servicio. No instalar como administrador de uso diario. Impedir que los clientes agreguen colas directas; no exponer puertos de impresoras (RAW 9100, LPR 515, IPP 631, WSD y protocolos adicionales detectados) a clientes; segmentar red/ACL del dispositivo y deshabilitar Wi-Fi Direct si corresponde. Sólo host autorizado puede alcanzar los dispositivos. Bloquear impresión USB alternativa mediante políticas de equipos administrados si es necesario. No es posible garantizar bloqueo contra administradores locales o personas con acceso físico/otra red no administrada.
El servicio debe verificar política antes de aceptar despachos. Cambios de configuración requieren confirmación administrativa, copia de seguridad y procedimiento de recuperación probado. No modificar permisos automáticamente durante fase de desarrollo.

### Persistencia y autorización
SQLite transaccional en host, spool privado ACL, hash del artefacto, identidad de operador y dispositivo obtenida de autenticación; nunca confiar en nombres enviados por clientes. Guardar cotización inmutable, opciones y destino en aprobación. Cambios requieren nueva cotización y nueva aprobación. Usar control de concurrencia y estados persistentes. Una interrupción al despachar requiere conciliación manual con identificador de spooler, no reintento ciego. Estado Submitted no garantiza salida física: verificar dispositivo cuando sea posible.
Retención configurable, limpieza de documentos y logs sin contenido sensible, cuotas de tamaño/páginas, protección de directorio y validación de documentos. No enviar documentos a servicios de terceros.

### Precio
Tarifas fijas o bandas de cobertura para color y escala de grises. El motor recibe análisis de páginas renderizadas según modo seleccionado; la cobertura visual es estimación y no mide consumo real de tinta. Calibrar por negocio, papel y driver. Política de redondeo y cargos adicionales se definirán. Los ejemplos de pruebas no son tarifas comerciales.

### Tecnología
.NET 10, WPF/MVVM para panel de operador, Windows Service para host, Named Pipes local con ACL, TLS y credenciales de dispositivo en red, SQLite para persistencia. La API de captura virtual es un componente empaquetado separado. Actualmente sólo el dominio y el inventario están implementados.

## Fuentes técnicas
- https://learn.microsoft.com/en-us/windows-hardware/drivers/devapps/print-support-app-v4-design-guide
- https://learn.microsoft.com/en-us/windows/win32/printdocs/setprinter
- https://learn.microsoft.com/en-us/windows/win32/printdocs/addprinter
- https://learn.microsoft.com/en-us/openspecs/windows_protocols/ms-prsod/f63d094a-36aa-40e3-af5b-ae8fccf7c746
