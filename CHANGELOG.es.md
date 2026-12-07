# Cambios

## [Unreleased]

## [2.18.0] - 2026-12-07

### Añadido

- **Revisión con IA dentro de Rewind**: una nueva pestaña de IA muestra observaciones concretas basadas en datos sobre esta ronda — medidas de la propia telemetría de la ronda (nunca un vídeo) — más varias tareas de práctica acordes con lo que muestran los datos. Usa el proveedor de IA o el modelo local configurado en Ajustes y es opcional; sin ninguno, la pestaña explica qué falta y qué configurar.

### Cambiado

- Armas en primera persona rehechas: **Vandal/Phantom** ganan ranuras tipo M-LOK en el guardamanos, blindaje por capas en el receptor con placas de acento y un freno de boca revisado; todo el arsenal estrena un acabado satinado más oscuro (gunmetal, polímero, cargadores) y manos, manga y acentos revisados; supresor del Ghost rediseñado.
- El Rewind 3D reconstruye el mapa con la calidad configurada en lugar de forzar calidad media.

### Corregido

- **La búsqueda de sensibilidad nunca se adaptaba estando activada.** Con "Buscar sensibilidad" activado, la búsqueda en vivo nunca ajustaba la sensibilidad (se quedaba en la de Valorant/personalizada). El coach en vivo ahora también corre en silencio (sus avisos en pantalla siguen desactivados si los tenías desactivados) para que la búsqueda reciba evidencia, y la evidencia de primeros disparos de la búsqueda ya no descarta prácticamente todos los intentos (los 0,3 s de silencio exigidos antes del flick excluían casi todos los enfrentamientos). Con la búsqueda desactivada, el comportamiento no cambia.

### Verificado

- Suite completa: **casos de Coach, fixtures locales de IA, previews de ejercicios, juegos de reacción**, todas las rutinas, smoke runs, sidecars de 3D Rewind, movimiento, culturas, sensibilidad y controles.
- Runs headless con un jugador simulado confirman que la búsqueda en vivo baja la sens ante sobrepasos repetidos (0,33 → 0,29) y la sube ante cortes repetidos (0,33 → 0,36), y no hace nada cuando está desactivada.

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
