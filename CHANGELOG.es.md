# Cambios

## [Sin publicar]

## [2.22.1] - 2026-12-27

### Cambiado

- **El selector de arma del menú y la pausa ahora responde Sí/No**: «No» se juega sin arma (balas al 100 % donde apunta la mira, como un entrenador de mira normal); «Sí» se juega con las armas de VALORANT: el arma propia de cada ejercicio («Sí» con «cada ejercicio su arma» debajo) o cualquier arma del arsenal, cambiando con las flechas o en el selector completo. Apagar las armas conserva tu elección de arma, y al volver a «Sí» con las flechas se restaura.

## [2.22.0] - 2026-12-27

### Añadido

- **Armas de VALORANT opcionales (Opciones → Ejercicios → «Armas de VALORANT», activadas por defecto)**: si las desactivas, todos los ejercicios se juegan sin arma, como un entrenador de mira normal: sin modelo de arma en mano, y las balas van al 100 % donde apunta la mira (sin dispersión, retroceso, zoom, error de movimiento/aterrizaje ni recargas). El daño sigue siendo tipo rifle, así que los disparos necesarios para matar en cada ejercicio no cambian. Con la opción activada el arsenal de VALORANT se queda tal cual, incluido el selector global de arma y los huecos de arma 1/2/3.

## [2.21.6] - 2026-12-18

### Añadido

- **Dos nuevos juegos de reacción: el test del chimpancé y la tabla de números** (cinco niveles y 16 intentos cada uno). En el test del chimpancé las casillas numeradas se ocultan tras el tiempo de memorización y las pulsas en orden ascendente de memoria; en la tabla de números buscas los números en orden ascendente en una cuadrícula mezclada contra reloj. La biblioteca de reacción crece a 60 juegos (35 sin apuntar, 25 con apuntar).

### Cambiado

- **Las previews de los ejercicios ahora juegan a un ritmo humano-pro legible**: la reacción, el desplazamiento del flick y la confirmación antes de disparar siguen los tiempos de un profesional, ajustados por ejercicio y nivel, en lugar de cambios casi instantáneos. Las previews con plazos solo se aceleran lo necesario para las cabezas que caducan.

### Corregido

- **Las previews ya no dejan caducar cabezas en los ejercicios multitarget con caducidad** (micro Pasu, vox target switch/click, VT MPspeedTS): la demo trabaja una cola estricta por plazo más próximo, gestiona una cabeza que se cruza delante de la fijada, nunca gasta una bala en la cabeza equivocada y solo acorta su intervalo entre disparos bajo presión de plazo.
- **Las previews de asomada, duelos de esquina, salto-asomada y jiggle-peek ya no pierden el duelo ni dejan escapar al bot**: la demo preapunta el ángulo mantenido, frena antes de exponerse y los bots de la demostración leen el señuelo al mismo ritmo que muestra la preview.

## [2.21.5] - 2026-12-17

### Añadido

- **Opciones → Vídeo → «Mostrar FPS + ms»**: lectura opcional y persistente de los fotogramas por segundo y el tiempo por fotograma (ms) arriba a la derecha durante los ejercicios. El contador de FPS propio de VALORANT sigue funcionando por separado.

### Cambiado

- **Las previews de los ejercicios ahora juegan como un pro impecable en todos los ejercicios con demo**: el jugador simulado usa la técnica óptima de cada familia (flicks, microajustes, tracking, sprays, transferencias, asomos contra bots), compensa la recuperación del retroceso del arma mientras apunta, atiende primero a los blancos que caducan y nunca dispara señuelos ni disparos en movimiento. Los ejercicios de mantener el disparo se indican como tales con su tiempo sobre el blanco.

### Corregido

- **Caídas de FPS al reiniciar, en juego libre y en tareas**: el menú ya no se limita a 60 FPS cuando el jugador no ha fijado un tope (solo el ejercicio en pausa y la pantalla de resultados bajan a 60), el límite en segundo plano sigue todas las notificaciones de foco/minimizado de la ventana, y el tope de fotogramas se aplica cuando la nueva sesión ya controla la pantalla en vez de competir con el reinicio del ejercicio. Además, las vistas del arma y los entornos se reutilizan entre ejercicios en lugar de reconstruirse.
- **«Técnica: línea a la altura de la cabeza» es estrictamente horizontal** tanto en el ejercicio como en su preview (todas las cabezas a la misma altura).
- **Los blancos de las previews ya no caducan ni se quedan sin impactar** en los ejercicios de micro/reflejos/arsenal/jigglepeek/caducidad: la demo se compromete con el flick, valida cada clic contra la cabeza aún viva y coloca los blancos de reflejos solo donde se ven desde el asomo.
- **El acceso directo del escritorio lleva el icono de la app**: el instalador ahora crea el acceso directo del escritorio por defecto y fija explícitamente el logo de la app como icono en todos los accesos que crea.

## [2.21.4] - 2026-12-13

### Corregido

- **La búsqueda de sensibilidad en juego libre ahora sí adapta**: al reiniciar una sesión libre se reutilizaba el coach en vivo de la partida anterior, cuyos ID de evidencia ya contados bloqueaban cada intento nuevo, así que la búsqueda se quedaba en cero evidencia para siempre. Ahora el coach se recrea en cada reinicio (verificado: la candidata se mueve y se guarda, p. ej. 0,30 → 0,246).
- **Un color de enemigo personalizado ahora tiñe también el cuerpo del objetivo**: elegir blanco (o cualquier color personalizado) ya no deja una bola oscura con el borde coloreado — la esfera toma el color elegido, mientras que los colores predefinidos mantienen el aspecto oscuro de VALORANT.
- **La sensibilidad encontrada ya no se fuerza dentro del Sens Finder ni del Crosshair Finder**, que corren su propia búsqueda y deben partir de tu sensibilidad real.
- **Lock-In ya no arranca una rutina vacía en el modo OTROS JUEGOS** cuando todos los pasos del preset se filtran (p. ej. un día de solo deathmatch): vuelve al menú.
- **La etiqueta de «último ejercicio» del menú en OTROS JUEGOS** muestra el nombre localizado correcto en vez de la clave cruda para ejercicios exclusivos de VALORANT.
- **Las previews de Site/Angle Clear ya no se congelan con errores repetidos** si la construcción de navegación en segundo plano falla (p. ej. falta el archivo de colisión de un mapa): el fallo se registra una vez y el jugador simulado se queda en el spawn.

## [2.21.3] - 2026-12-12

### Añadido

- **Las rutinas también están en el modo OTROS JUEGOS**: el acceso a Rutinas y el botón de Calentamiento (Lock-In) ya no se ocultan ahí; la biblioteca de rutinas, su reproducción y los planes Lock-In se filtran a pasos genéricos de aim (los pasos tácticos/peek/spray/deathmatch se saltan), así que las rutinas funcionan igual en ambos modos de juego.

### Cambiado

- **La búsqueda de sensibilidad ahora funciona en cada ejercicio, paso de playlist, paso de rutina y sesión libre.** La elegibilidad ya no excluye movimiento, tracking, free play ni sesiones con coach suspendido (rutinas/calentamiento): solo la detienen un desplazamiento externo de sensibilidad (shifter de rutina, multiplicador de playlist ≠ ×1, ronda A/B) o los buscadores dedicados, que conservan la prioridad. En rutinas la telemetría se graba solo para la evidencia de búsqueda (las indicaciones siguen apagadas y las partidas siguen sin contar como estadísticas).

### Corregido

- **La evidencia de búsqueda ahora se acumula entre mediciones en vez de reiniciarse cada ventana de 15 segundos**, para que los ejercicios lentos (ritmo de peek) y los ciclos cortos de juego libre lleguen a una conclusión; los ejercicios de tracking aportan evidencia de arrastre sobre la trayectoria (ir por detrás del blanco de forma consistente sube la sensibilidad; ir por delante la baja), y el resto usa la evidencia direccional del primer disparo.
- **Las tareas de playlist con multiplicador ×1 ya no bloquean la búsqueda** (su SessionSens es la sensibilidad normal, no un desplazamiento externo).

## [2.21.2] - 2026-12-11

### Añadido

- **El coach de IA ahora puede proponer su propia candidata de sensibilidad.** Recibe la evidencia cruda de aterrizaje (sesgo en radios de objetivo, gain, conteos de sobrepasos/cortos) y puede proponer un valor dentro de guardrails duros (±18% de la actual, 15–100 cm/360, dirección acorde a la evidencia medida, nunca contra una candidata local fuerte). Todo lo aceptado aún debe ganar la prueba A/B equivalente antes de aplicarse; el panel muestra la candidata de la IA junto a la del coach local.

### Cambiado

- **La búsqueda de sensibilidad en vivo converge en vez de oscilar**: los pasos se dimensionan con el sesgo medio de aterrizaje medido, crecen mientras la evidencia sigue en la misma dirección y se encogen permanentemente en cada inversión; la banda de búsqueda pasa de ±12% a ±18% de la baseline.
- **El coach lee la magnitud de aterrizaje también en partidas antiguas**: el error medio con signo ahora se deriva de los grados medios de sobrepaso/corto ya guardados, así que las grabaciones anteriores a la clave de sesgo también alimentan la señal de magnitud (y reciben recomendaciones bien dimensionadas).

### Corregido

- **Una sensibilidad encontrada ahora sobrevive al cerrar la app.** Al reanudar se reancla a la baseline/DPI actuales en vez de descartarse si cambiaron, se persiste en cuanto arranca una búsqueda (no solo tras el primer ajuste), y se aplica como sens de juego en cualquier ejercicio —también en secciones donde la búsqueda no puede correr (tracking, movimiento)— en vez de volver en silencio a la sensibilidad de VALORANT. Las candidatas encontradas en una sección también valen en las demás.
- **Una configuración de VALORANT no encontrada ya no sobrescribe tu sensibilidad personalizada** con su 1.0 por defecto al arrancar (la lógica de seguir la importación ahora exige que la importación haya encontrado VALORANT de verdad).

## [2.21.1] - 2026-12-11

### Cambiado

- **El selector de juegos ahora son dos botones grandes** (el juego activo es una píldora sólida de acento y el otro una caja con borde) en vez de texto tenue casi invisible, y las opciones no seleccionadas en todos los selectores segmentados (niveles, deathmatch…) son más claras.

### Corregido

- **Tirones en los menús**: el proceso ahora pide resolución de timer de 1 ms para que el tope de 60 FPS del menú se marque con precisión en vez de judder con el timer de Windows por defecto (15,6 ms); la lista de modos del menú se construye una vez y se cachea en vez de instanciar ~365 modos en cada visita; y la animación de entrada de la biblioteca solo anima las primeras filas visibles en vez de ~430 a la vez.

## [2.21.0] - 2026-12-11

### Añadido

- **Selector de juegos en el menú principal (VALORANT / OTROS JUEGOS).** Al elegir OTROS JUEGOS se oculta todo lo propio de VALORANT (ejercicios tácticos/peek/spray, mapas, armas, deathmatch, agentes, rutinas) y solo quedan ejercicios genéricos de aim sin movimiento del jugador (flicks, tracking, micro, reflejos, reacción), para jugadores que vienen de otros shooters.
- **Las habilidades abren solo sus ejercicios.** Al hacer clic en una habilidad del perfil del ENTRENADOR (Flick, Precisión, Tracking, Reacción, Colocación, Control de ráfaga, Movimiento, Utilidad) se abre una pantalla solo con los ejercicios que entrenan esa habilidad, los curados primero.
- **Modo de iluminación del mapa y colores personalizados de paredes y suelo** (Ajustes → Vídeo): ambiente de Día / Atardecer / Noche (o el propio del mapa) para todos los mapas, más selectores de tinte de paredes y suelo (blanco = colores propios del mapa) que también tiñen el arte real de los mapas.
- **Informe de investigación de latencia** (`reports/Latencia mínima en Godot Windows.md`): presupuesto cuantificado de entrada a fotón y palancas ordenadas, con fuentes de Godot/Windows/NVIDIA.

### Cambiado

- **Pantalla de Estadísticas rediseñada** con el mismo lenguaje minimalista que Tiempos de reacción (fondo plano, enlaces discretos, titular grande y fino, filas con hairlines) y más rápida al abrir (hover por señales, lista de modos en caché, partidas agrupadas en una pasada).
- **Todas las pantallas restantes comparten el diseño minimalista**: fondo plano, titulares finos y enlaces de cabecera discretos en vez del botón rojo VOLVER (Ajustes, Entrenador, Sensibilidad, Agentes, Academia, Crear tareas, Convertidor, Preparación, Práctica guiada).
- **Presentación de latencia mínima**: FPS sin tope con cualquier ajuste de VSync (Mailbox ya no se capa al refresco, combinación medida como ~1 frame en cola más judder), swapchain de doble buffer (2 imágenes), latencia de salida de audio 15 → 6 ms, telemetría grabada a los 240 Hz nativos del análisis en vez de en cada frame sin cap, y prioridad de proceso AboveNormal.

### Corregido

- **El entrenador de sensibilidad ahora sí puede recomendar.** Su señal principal solo contaba sobrepasos frente a cortos, así que un reparto ~50/50 lo dejaba en «mantén» para siempre por muchos datos que hubiera. Ahora también lee el sesgo medio de aterrizaje (cuánto se pasa o se queda corto del centro, en radios de objetivo) de todas las familias de ejercicios, más una señal de gain absoluto que funciona con partidas ya grabadas.
- **Todos los ejercicios alimentan el análisis de sensibilidad**: los ejercicios fuera de la categoría Sensibilidad (reacción, spray, cursos, armas) ahora aportan evidencia direccional del primer disparo, y las partidas de todas las secciones cuentan para el perfil global.
- **Juntas de panel de los muros del blockout eliminadas** (las rayas verticales y la franja añadidas antes se veían como defectos).

## [2.20.0] - 2026-12-10

### Cambiado

- Los bots a más de 25 m ahora avanzan su esqueleto a 30 Hz en vez de a partir de 45 m (los que están fuera de pantalla ya se saltaban): el tiempo de proceso en deathmatch baja un poco más en escenas densas, sin cambio visible.

### Corregido

- **La búsqueda de sensibilidad ahora sí busca.** Dos defectos la mantenían en la sensibilidad de Valorant: al activar el buscador, la sensibilidad en vivo seguía en el fallback de Valorant/categoría hasta el primer ajuste (ahora corre siempre sobre la candidata de la búsqueda mientras está activo), y la evidencia solo contaba primeros tiros fallados — sobrepasar el flick y corregir acertando no generaba evidencia alguna. Ahora también cuentan los primarios que terminan pasado/corto, así que un sobrepaso corregido y consistente sí mueve la sensibilidad (verificado en headless: gridshot sobrepasando 0,25 → 0,22 de suelo, el undershoot la sube, y con el buscador desactivado no se toca).

## [2.19.0] - 2026-12-09

### Añadido

- **Estudio de tareas** (menú: CREAR TAREAS): crea tu propia sesión tarea a tarea — la biblioteca completa de ejercicios por categorías con buscador, minutos (1–60), multiplicador de sensibilidad y subida de cámara (coach / activada / desactivada) por tarea, reordenar y quitar, y guardar como serie o empezar al instante. El panel opcional convierte una frase en tareas («10 min de flicks, 5 de counterstrafe, sens ×1.2») con tu proveedor de IA configurado (validación estricta contra el registro local de ejercicios) o, sin proveedor, con un parser local integrado. Nada sale del PC hasta que pulsas un botón.

### Cambiado

- **Colisión de mapas regenerada a vóxeles de 0,35 m** en los 13 mapas: los ficheros publicados eran un subconjunto estricto de una regeneración nueva (faltaba colisión en zonas, 0 celdas obsoletas), y la rejilla más fina recorta ~20 % la sobre-aproximación sólida en las zonas de drill — las paredes diagonales y los bordes de ventana abrazan mejor el arte visible, sin coste medible por frame.
- **Recorte de esqueletos de bots**: los bots fuera del frustum de la cámara ya no avanzan su animación cada frame (los visibles lejanos avanzan a 30 Hz). El tiempo de proceso en deathmatch bajó aproximadamente a la mitad en las mediciones (~15 ms → ~10 ms de mediana).
- Las 4 variantes de bot se precalientan durante la cuenta atrás.

### Corregido

- Los crates del blockout ya no quedan hasta 3 cm dentro de su caja de colisión (ahora 6 mm): apoyarse en un crate ya no se siente como un borde invisible.
- La colisión de la puerta giratoria de Lotus usa segmentos más finos y sobresale menos del disco visible al girar.

### Verificado

- Self-test completo: **698 casos del coach, fixtures de IA local, previews de ejercicios, reaction games**, rutinas, movimiento, culturas, sensibilidad y controles.
- Auditorías de colisión: diferencia publicado-vs-regenerado (0 celdas obsoletas en los 13 mapas), alcanzabilidad sin cambios con 0 fallos, y una auditoría de líneas de visión que prueba que todo bloqueo impacta arte real.
- Estudio de tareas ejercitado de extremo a extremo, incluida una ronda real con tu proveedor que validó y añadió sus tareas.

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
