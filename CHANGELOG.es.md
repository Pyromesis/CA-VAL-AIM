# Cambios

## [Unreleased]

## [2.17.0] - 2026-11-30

### Añadido

- Un asistente de primera ejecución permite elegir **inglés/español**, el **juego de entrenamiento** (VALORANT, CS2, Apex, Overwatch 2, Fortnite, Call of Duty, Rainbow Six Siege u otro FPS) y si se usa **configuración VALORANT de solo lectura o valores estándar de la app**. Los ajustes existentes no muestran el asistente y ambas opciones siguen siendo editables. Otros juegos expresan intención de entrenamiento y nunca se importan ni se simulan.
- Una pestaña dedicada de **IA dentro de Aim Coach** analiza bajo demanda todo el perfil agregado. Devuelve evidencia validada y hasta cuatro tareas seguras, crea una playlist real conservando los minutos de cada tarea y explica la candidata local de sensibilidad. Los cambios de sensibilidad exigen el flujo A/B equivalente, los resultados obsoletos no pueden crear planes y el Coach local sigue disponible sin conexión.
- Elige **NVIDIA, OpenAI, Grok, Anthropic Claude o Google Gemini** para el análisis alojado. Cada proveedor tiene una clave cifrada independiente con DPAPI, un modelo predeterminado documentado y solicitudes estructuradas específicas; no hay fallback automático ni reintentos de pago.
- La **IA local opcional** ofrece descargas de Qwen2.5 0.5B, 1.5B y 7B con parámetros, licencias Apache 2.0, tamaños exactos y hashes SHA-256. Un runtime llama.cpp Vulkan verificado por separado ejecuta inferencia solo en loopback. Nada viene preinstalado, las descargas requieren una acción explícita y pueden cancelarse; las instalaciones de solo lectura explican la carpeta escribible necesaria en vez de omitir permisos.
- El menú principal y Ajustes → Acerca de incluyen **DONATE** (la página fija de PayPal solo se abre tras un clic; la app no inicia ningún pago) y Ajustes incluye **EMAIL BUG** para `ca.next.project@gmail.com`. El botón de actualización siempre ofrece **CHECK FOR UPDATES** en lugar de texto pasivo.
- El instalador y los assets de release usan **`CA-VAL-AIM-<version>-Setup.exe`**.

### Verificado

- Suite completa: **691 casos de Coach, 32 fixtures locales de IA, 365 previews, 50 juegos de reacción**, todas las rutinas, smoke runs, sidecars de 3D Rewind, movimiento, culturas, sensibilidad y controles.
- El Setup real se instaló con **13 mapas, FileVersion 2.17.0.0, 32/32 fixtures locales y una desinstalación limpia**, todo con código 0.
- La configuración del proveedor se captura al iniciar la petición y los análisis locales se serializan. Ninguna clave real se incluyó ni se llamó durante la validación.
