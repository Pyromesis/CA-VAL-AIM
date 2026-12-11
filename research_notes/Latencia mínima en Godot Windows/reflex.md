# NVIDIA Reflex / Reflex 2 — conceptos, ahorros medidos y qué transfiere a Godot 4.7 C# (Vulkan, RTX 4060 Ti, sin SDK de Reflex)

## 1. ¿Cuántos ms añade la cola de renderizado y cómo lo elimina Reflex paso a paso?

### Takeaway
La cola añade aproximadamente `profundidad_de_cola × tiempo_de_frame_GPU` cuando hay saturación GPU-bound: eliminar ~2–3 frames en cola ahorra ~33–50 ms a 60 FPS, ~17–25 ms a 120 FPS y ~8–12,5 ms a 240 FPS (ilustración aritmética, no medición). Reflex no desactiva la cola: vacía el "una entrada en espera" mediante pacing dinámico — duerme la CPU antes de muestrear entrada/simulación y envía el trabajo justo cuando la GPU queda libre — y eso es exactamente lo que un limitador bien colocado imita.

### Cited Findings
- El pipeline completo es periférico → muestreo → simulación → envío a render → driver → **cola de render** → GPU → composición → scanout → respuesta de píxel; la cola existe para mantener la GPU alimentada y suavizar frametimes, pero añade latencia de forma significativa — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- En el ejemplo GPU-bound de NVIDIA (vsync off), la CPU ejecuta más rápido que la GPU y puede adelantar trabajo, pero en DX11/DX12/Vulkan el número de frames que el hilo de envío puede adelantar está limitado (en su diagrama, dos) — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- Con Reflex SDK la cola "prácticamente desaparece": no se desactiva, se vacía; el juego pacea la CPU para que no se adelante, envía trabajo justo a tiempo sin huecos GPU, y al empezar el trabajo de CPU más tarde las entradas se pueden muestrear "en el último milisegundo posible" — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- NVIDIA describe el resultado como un limitador de FPS dinámico: "como un buen limitador in-game", pero sin fijar un FPS concreto, puede superar el límite y mantenerse en el "dulce" de latencia — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- En el caso CPU-bound no hay cola (la CPU no puede adelantarse a la GPU) y por eso es un estado de menor latencia; bajar ajustes suele crear ese estado y además reduce el tiempo de render GPU, lo que explica por qué el juego "se siente" más responsivo — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- Ultra Low Latency Mode del driver se parece al SDK, pero sin control del pipeline no puede eliminar la contrapresión sobre CPU/juego que causa la cola, por eso su beneficio es generalmente menor — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- El SDK exige integración en el motor (dependencias NVAPI, entorno de desarrollo C++) y ofrece además métricas por etapa (entrada, simulación, envío, driver, cola, render GPU) — [Source](https://developer.nvidia.com/performance-rendering-tools/reflex)
- **Medición independiente (TechPowerUp, LDAT v2, monitor 240 Hz, RTX 2080 Super, i9-9900K, 1440p, 100 iteraciones por test):**
  - Overwatch Low (400 FPS capado, no GPU-bound): Reflex OFF 13,3 ms → Reflex ON 13,3 ms → ON+Boost 13,3 ms de media, sin cambio — [Source](https://www.techpowerup.com/review/nvidia-reflex-review-test-ldat-v2/3.html)
  - Overwatch High (~256 FPS): 25,7 ms → 16,8 ms (−8,9 ms, −35 %); mínimo 19,2→10,6 ms, máximo 32,8→22,6 ms — [Source](https://www.techpowerup.com/review/nvidia-reflex-review-test-ldat-v2/3.html)
  - Overwatch Epic con escala 200 % (~61 FPS, muy GPU-bound): 82,3 ms → 35,0 ms (−47,3 ms, −57 %); mínimo 70,7→24,1 ms, máximo 96,3→45,7 ms; un limitador manual a 60 FPS dio 37,4 ms, cercano pero peor — [Source](https://www.techpowerup.com/review/nvidia-reflex-review-test-ldat-v2/3.html)
  - Rainbow Six Siege Ultra (~166 FPS): 22,4→17,5 ms (−4,9 ms); High (~214 FPS): 17,9→15,7 ms; Low (~268 FPS): 15,8→13,5 ms — [Source](https://www.techpowerup.com/review/nvidia-reflex-review-test-ldat-v2/3.html)
  - CPU-bound forzado (2 núcleos, sin HT ni turbo): Overwatch Low 28,2 ms → ON 22,8 ms → ON+Boost 22,4 ms, y el máximo cae de 62,4 a 42,3 ms con Boost; el beneficio ahí es menor (~20 %) que en GPU-bound — [Source](https://www.techpowerup.com/review/nvidia-reflex-review-test-ldat-v2/3.html)
- **Claim del fabricante (separar de lo anterior):** Reflex reduce la latencia de PC "una media del 50 %" en juegos competitivos, y con una GTX 1660 Super se anuncia hasta un 33 % de mejora de responsiveness — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-2-even-lower-latency-gameplay-with-frame-warp/); [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- Aritmética de la cola (derivación propia a partir de `ms_por_frame = 1000/FPS`, no una medición publicada por-Hz): con N frames esperando delante del frame actual, la espera ≈ N × frametime:

  | FPS de render GPU | 1 frame (ms) | 2 frames (ms) | 3 frames (ms) |
  |---|---|---|---|
  | 60 | 16,7 | 33,3 | 50,0 |
  | 120 | 8,3 | 16,7 | 25,0 |
  | 144 | 6,9 | 13,9 | 20,8 |
  | 240 | 4,2 | 8,3 | 12,5 |
  | 360 | 2,8 | 5,6 | 8,3 |

  La profundidad efectiva no es un número único: depende de frames-in-flight del swapchain, `max pre-rendered frames` del driver, si la API bloquea en `vkAcquireNextImage`/Present, y de si hay vsync/FIFO encima.

### Inferences
- Los ahorros independientes encajan con "eliminar ~2–3 frametimes de cola": −47,3 ms a ~61 FPS ≈ 2,9 frametimes; −8,9 ms a ~256 FPS ≈ 2,3 frametimes; −4,9 ms a ~166 FPS ≈ 0,8 frametimes; a 400 FPS sin saturación el ahorro es 0 porque no hay cola que eliminar. Conclusión transferible: **el ahorro crece con el frametime GPU y solo aparece si la cola está llena**.
- La variable que manda es el FPS de *render* (duración del trabajo GPU), no la Hz del monitor per se. A 240 Hz con el juego a 400 FPS CPU-bound, la cola es ~0 y Reflex no ahorra nada medible; a 60 FPS GPU-bound, aunque el monitor sea de 240 Hz, cada frame en cola cuesta 16,7 ms.
- Con vsync FIFO hay una segunda espera encima: el frame además espera a un flip en vblank, hasta un intervalo de refresco completo (16,7 ms a 60 Hz, 4,2 ms a 240 Hz), lo que en Godot/Vulkan medido llega a varios frames (ver §3 y §6).
- El mecanismo paso a paso de Reflex que hay que replicar es: (1) no empezar simulación antes de tiempo — insertar idle/sleep *antes* de muestrear entrada; (2) muestrear entrada lo más tarde posible dentro del frame; (3) enviar el trabajo de render justo cuando la GPU va a quedar libre (ni antes: cola; ni tarde: burbuja GPU); (4) mantener relojes GPU altos solo si CPU-bound (Boost ≈ Prefer Maximum Performance).

### Gaps
- No encontré en las fuentes primarias de NVIDIA una tabla textual ms-por-Hz (60/120/240) con cifras absolutas: sus gráficos de ahorro son imágenes sin valores numéricos extraíbles en texto. La tabla anterior es aritmética derivada y debe citarse como tal, no como medición de NVIDIA.
- La definición exacta de "pre-rendered frames = 3" varía por vendedor/API (¿incluye el frame en curso en GPU, el último en scanout, el frame de composición DWM?). No hay una fuente primaria única que fije el conteo; por eso el rango 2–3 frames es más honesto que un número cerrado.
- Battlenonsense/Optimum Tech no aportaron en esta búsqueda datos LDAT reproducibles con metodología citable más allá de lo ya cubierto por TechPowerUp/Blur Busters; no se han usado cifras de foros/Reddit como evidencia.

## 2. Reflex 2 / Frame Warp ("FrameFX"): ¿relevante para un juego sin frame generation?

### Takeaway
Frame Warp no es generación de frames ni sustituye a DLSS Frame Generation: es reproyección tardía del *último frame real* a la posición de cámara más reciente. En un FPS sin FG aportaría solo en movimientos de cámara (el % anunciado no aplica a disparos/flashes), y aun así exige integración de motor (color+profundidad+warp justo antes de scanout) que Godot C# no ofrece.

### Cited Findings
- No localicé una fuente primaria de NVIDIA que defina "FrameFX" como tecnología separada; el término verificado en NVIDIA es **Frame Warp**, la segunda mitad de Reflex 2 — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-2-even-lower-latency-gameplay-with-frame-warp/)
- Frame Warp muestrea la posición de cámara más reciente de la CPU (calculada mientras la GPU renderiza) y desplaza/warpea el frame ya renderizado justo antes de enviarlo a la pantalla, rellenando los huecos con un algoritmo predictivo que usa cámara, color y profundidad de frames previos — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-2-even-lower-latency-gameplay-with-frame-warp/)
- Ejemplo del fabricante en THE FINALS (4K, RTX 5070, ajustes máx.): 56 ms sin Reflex → 27 ms con Reflex Low Latency → 14 ms con Frame Warp (−75 % total; NVIDIA afirma que Warp corta "casi un frametime entero" adicional) — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-2-even-lower-latency-gameplay-with-frame-warp/)
- El origen es investigación de NVIDIA Research (2019–2020): actualizar frames tras renderizarlos con entrada de ratón más reciente eliminaba >80 % de la penalización de latencia en su tarea de puntería, y redujo el tiempo de completar objetivos un 30 % en su experimento — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-2-even-lower-latency-gameplay-with-frame-warp/)
- NVIDIA afirma que Frame Warp ahorra en escenarios CPU-bound y GPU-bound, y en VALORANT a 800+ FPS en RTX 5090 reporta <3 ms de latencia de PC con Reflex 2 — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-2-even-lower-latency-gameplay-with-frame-warp/)
- La página de desarrollador resume las dos piezas: Low Latency Mode (sincroniza CPU/GPU para render just-in-time) y Frame Warp (muestrea la posición más reciente del ratón y warpea el frame justo antes de scanout), y lista además métricas de latencia por etapa — [Source](https://developer.nvidia.com/performance-rendering-tools/reflex)
- El beneficio de la generación de frames es ortogonal y negativo para latencia de entrada: los frames generados se apoyan en dos frames reales y la entrada solo se muestrea en los reales, por lo que a igual FPS mostrado un juego con FG tiene peor latencia que sin FG (discusión técnica de Blur Busters sobre FG) — [Source](https://blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/5)

### Inferences
- **Veredicto para este proyecto (sin FG, en Godot): Reflex 2 es marketing en la práctica.** Warp solo adelanta la *cámara* (giro de vista); no adelanta el timestamp de un disparo, un hitmarker o un flash de fogueo, que nacen en simulación. En un aim-trainer el grueso de la latencia percibida en flicks incluye cámara, así que el concepto no es vacío, pero el −50 % adicional anunciado presupone frames largos GPU-bound y un warp con profundidad/color del motor.
- Una aproximación casera en Godot (reproyectar un quad final con el delta de cámara desde el último `_Input`) es posible en teoría, pero: (a) sin profundidad del frame ya renderizado aparecen huecos en bordes/disoclusiones; (b) warp mueve también HUD/mira si no se separa; (c) el desplazamiento se aplica tras el render, no puede corregir posición de enemigos ni estado de simulación. Coste/beneficio malo frente a simplemente muestrear el ratón más tarde (§6).
- Sí es transferible la *idea* de NVIDIA Research que hay detrás: muestrear ratón lo más cerca posible del envío del frame (o incluso desacoplar cámara de render, renderizar cámara con input más fresco que el resto de la simulación). Eso sí se puede aproximar en C# aplicando el último delta de ratón justo antes del draw de la cámara.

### Gaps
- "FrameFX" no apareció como nombre oficial en las fuentes primarias consultadas; si el término procede de documentación de otro motor/vendor, no se pudo verificar aquí y no debe citarse como sinónimo de Frame Warp sin fuente.
- No hay mediciones independientes LDAT de Frame Warp en las fuentes accesibles: el 56→27→14 ms es cifra de fabricante en un solo título/escenario. La guía posterior de NVIDIA para THE FINALS reporta 50→26→13 ms, valores distintos del mismo juego según configuración — ambas son claims de vendor, no reproduccciones independientes.
- No consta soporte de Frame Warp vía Streamline para cualquier motor: sigue requiriendo integración del juego (profundidad, cámara, punto de warp pre-scanout).

## 3. Anti-Lag (AMD) y equivalentes de SO/driver: ¿qué puede hacer un Vulkan "plano" sin SDKs de vendor?

### Takeaway
Anti-Lag de AMD, Ultra Low Latency de NVIDIA y Reflex hacen lo mismo conceptualmente — frenar la CPU antes de muestrear entrada para que no se adelante a la GPU. Una app Vulkan sin SDK puede replicar el 80 % con tres palancas propias: modo de presentación, nº de imágenes/frames-in-flight, y un pacing con sleep antes del input; el resto (Ultra Low Latency del driver, Max Frame Rate, Prefer Maximum Performance) es configuración de usuario por-exe, no código del juego.

### Cited Findings
- La propuesta `VK_AMD_anti_lag` (Vulkan) expone exactamente el mecanismo: el driver pacea la CPU para que no se adelante a la GPU, y `vkAntiLagUpdateAMD` se llama *inmediatamente antes de procesar la entrada*, pudiendo bloquear un tiempo finito para reducir latencia; acepta además un `maxFPS` — [Source](https://docs.vulkan.org/features/latest/features/proposals/VK_AMD_anti_lag.html)
- Anti-Lag clásico de AMD (driver) paceaba la CPU desde fuera del juego; Anti-Lag 2 mueve el punto de inserción al momento óptimo dentro de la lógica del juego, justo antes de muestrear controles — [Source](https://docs.vulkan.org/features/latest/features/proposals/VK_AMD_anti_lag.html)
- NVIDIA Ultra Low Latency Mode (panel de control) reduce la cola de render pero "no puede eliminar la contrapresión sobre el juego y la CPU" como el SDK integrado; con ambos activos, manda Reflex — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- El modo Boost de Reflex y la opción Prefer Maximum Performance del driver equivalen a impedir el ahorro de energía GPU para mantener relojes altos en CPU-bound, a costa de consumo — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- En la composición influye el modo de pantalla: DWM añade trabajo de composición en windowed/borderless; NVIDIA recomienda fullscreen exclusivo para minimizar latencia de composición — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- Mediciones Godot (tester de latencia con cursor hardware, RTX 3070, Windows 11, 60 Hz, VRR off, sin carga simulada): en Forward+ Vulkan con presentación DXGI layered por driver, `vsync disabled` = 0–1 frames de retraso de swapchain, `vsync mailbox` (queue=2, swapchain=3) = 1 frame, `vsync enabled` (queue=2, swapchain=3) = 5 frames y con queue=1/swapchain=2 = 3 frames; la capa DXGI layered añade ~1 frame — [Source](https://github.com/KeyboardDanni/godot-latency-tester)
- En el mismo tester con presentación nativa Vulkan en ventana: vsync enabled = 2 frames, mailbox = 1–3 frames, disabled = 1–3 frames; en fullscreen nativo: enabled = 4 frames (queue=2, swap=3) o 2 frames (queue=1, swap=2), mailbox = 1–3 frames — [Source](https://github.com/KeyboardDanni/godot-latency-tester)
- Godot 4.7 expone `DisplayServer.VSyncMode`: DISABLED (sin sync, FPS ilimitado), ENABLED (solo en vblank, limitado al refresco), ADAPTIVE, y MAILBOX (muestra la imagen más reciente en cada vblank, FPS ilimitado; "funciona mejor renderizando al menos el doble de frames que el refresco") — [Source](https://docs.godotengine.org/en/4.7/classes/class_displayserver.html)
- El tracker de ese mismo proyecto lista como mejoras pendientes en Godot los *waitable swapchains* (Vulkan/D3D12) y un *low latency mode* de RenderingDevice — es decir, a día de esas notas el equivalente a "esperar al último flip con wake-up temporizado" no está en stock — [Source](https://github.com/KeyboardDanni/godot-latency-tester)

### Inferences
- Equivalencia práctica sin SDK: `Anti-Lag/Reflex ≈ sleep antes del input + cola mínima`, y eso en Vulkan "plano" se aproxima con (i) swapchain de 2 imágenes y frames-in-flight = 1–2 (menos imágenes = menos sitio donde esperar), (ii) present mode MAILBOX o IMMEDIATE según se tolere tearing, (iii) en código de juego, un freno temporizado antes de leer input que sustituya al `vkAntiLagUpdateAMD` de AMD (que en una RTX 4060 Ti no existe: es extensión AMD).
- En Windows/NVIDIA, el equivalente "de usuario" sin tocar código es por-exe: Low Latency Mode = Ultra, Max Frame Rate ligeramente por debajo del refresco (con VRR), y Prefer Maximum Performance si CPU-bound. El juego puede *sugerir* estos ajustes en su UI/docs, pero sin NVAPI desde C# no puede imponerlos de forma soportada.
- FIFO (vsync enabled en Godot) es el peor modo de los medidos en Godot/Vulkan (hasta 4–5 frames a 60 Hz ≈ 67–83 ms de retraso de swapchain en ese tester sin carga). Mailbox es el compromiso sin tearing; disabled/immediate es el mínimo con tearing.
- Ojo a la semántica de Godot: según la doc 4.7, DISABLED y MAILBOX declaran "Framerate is unlimited (regardless of Engine.max_fps)" — hay que verificar empíricamente si `Engine.max_fps`/limitadores in-game siguen recortando en esos modos antes de diseñar el pacing del juego sobre esa palanca (ver §6).

### Gaps
- `VK_AMD_anti_lag` aparece en docs.vulkan.org como *proposal*: no consta en esta búsqueda como extensión KHR final ni su disponibilidad en drivers AMD actuales para Vulkan. En cualquier caso en hardware NVIDIA no aplica.
- Las mediciones del tester de Godot son de un único autor/sistema (RTX 3070, sin carga, método de foto con cursor hardware): los contar frames son orientativos y dependientes de versión de Godot — su propio tracker señala resultados distintos por GPU/driver. No deben extrapolarse como "ms de click-to-photon" absolutas.
- No se verificó en esta búsqueda si Godot 4.7 final expone ya `frame_queue_size=`/`swapchain_image_count=` como ProjectSettings estables y con qué nombres exactos; el tester las usa, pero conviene confirmar en el editor 4.7 antes de fijarlas (ver también estado local del proyecto en §6).

## 4. ¿Capar FPS ligeramente por debajo del refresco (p. ej. 235–237 en 240 Hz) bate al uncapped? Jitter vs media

### Takeaway
Con VRR (G-SYNC/FreeSync), capar 2–3 FPS por debajo del refresco evita el "techo" VRR que reintroduce latencia de vsync fijo, a un coste de frametime casi despreciable a 240 Hz (+0,05 ms). Sin VRR y con el juego muy por encima del refresco, uncapped suele ganar en media pero pierde en jitter/cola; la decisión correcta depende de dónde se duerme (antes del input vs después del envío) y de la varianza del frametime, no solo del FPS medio.

### Cited Findings
- Blur Busters (G-SYNC 101, metodología con input-lag medido): bastan 2 FPS por debajo del máximo para evitar el techo G-SYNC a cualquier tasa de refresco, y recomiendan −3 FPS como margen seguro; probaron 0, −1, −2 y −10 FPS y por debajo de −2 no hay mejora — limitar más incluso *aumenta* ligeramente la latencia a refrescos bajos porque el frametime crece — [Source](https://blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/5)
- La receta publicada es G-SYNC on + V-Sync on en driver + límite de FPS mínimo 3 por debajo (57@60 Hz, 97@100 Hz, 117@120 Hz, 141@144 Hz…) — [Source](https://blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/14)
- TechPowerUp comparó Reflex (limitador dinámico integrado) con un limitador manual a 60 FPS en Overwatch GPU-bound a ~61 FPS: media 35,0 vs 37,4 ms y desviación típica 5,2 vs 6,3 ms a favor de Reflex; ambos muy mejores que 82,3 ms uncapped — [Source](https://www.techpowerup.com/review/nvidia-reflex-review-test-ldat-v2/3.html)
- En Rainbow Six Siege, Reflex redujo la desviación típica en High (3,9→2,7 ms) pero no en Ultra (3,0→3,0 ms) ni en Overwatch Epic (5,3→5,2 ms): el ahorro es sobre todo de *media*, la variabilidad residual la sigue mandando el propio frametime — [Source](https://www.techpowerup.com/review/nvidia-reflex-review-test-ldat-v2/3.html)
- NVIDIA reconoce que su pacing se comporta "como un buen limitador in-game" pero dinámico, y que al empezar la CPU más tarde la latencia de muestreo de entrada se reduce a la vez que la cola — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)

### Inferences
- Coste aritmético del cap (derivación: `1000/FPS_cap − 1000/Hz`): capar −3 FPS cuesta +0,88 ms de frametime a 60 Hz (57 FPS), +0,21 ms a 120 Hz (117), +0,05 ms a 240 Hz (237). A cambio evita caer en modo vsync fijo por encima del rango VRR, que puede reintroducir hasta un intervalo de refresco de espera por frame. A 240 Hz el intercambio es claramente favorable con VRR; a 60 Hz hay que medirlo.
- Jitter vs media: sin cap y GPU-bound, la cola se satura y la latencia de un input concreto depende de cuántos frames lleve por delante (varianza alta, cola de hasta `profundidad × frametime`). Con cap bien colocado (sleep *antes* de input), la espera de muestreo se vuelve casi uniforme entre 0 y un frametime (media ≈ frametime/2). En el extremo (juego a 400 FPS en monitor 240 Hz sin VRR), capar a 237 *sube* la espera media de muestreo de ~1,25 ms a ~2,1 ms pero elimina tearing y el riesgo de cola; uncapped gana en media si la GPU nunca satura.
- Regla práctica que se deriva de todo lo anterior: (a) con VRR → cap a Hz−3 (o el buffer equivalente que fije Reflex/ULL si se usa driver), colocado lo más temprano posible en el frame; (b) sin VRR y buscando mínimo absoluto → vsync off/mailbox uncapped *solo si* el frametime es estable y la GPU no satura; si satura, un cap a ~90–95 % del FPS medio alcanzable (no del refresco) recorta la cola sin perder apenas throughput, como muestran los 35,0 vs 37,4 ms de TPU.
- Un limitador que duerme *después* del envío (bloqueando en Present) no da el beneficio de Reflex: la entrada ya se muestreó hace un frame. El punto de inserción manda tanto como el valor del cap.

### Gaps
- Blur Busters publica las curvas de latencia vs cap en imágenes/gráficas; la fuente textual accesible da el veredicto (−2 basta, −3 seguro, −10 no mejora) pero no una tabla ms-por-cap extraíble. No se inventan esos ms aquí.
- No se encontró un estudio independiente que compare, con LDAT y en el mismo sistema, "237 capados vs uncapped 400 FPS" en un juego CPU-bound a 240 Hz: la recomendación para ese caso es inferencia desde el mecanismo, no medición directa.
- La fórmula exacta del buffer VRR automático de Reflex/ULL (reportada en foros como ~0,3 ms bajo el frametime de refresco, p. ej. ~225 FPS en 240 Hz) no se pudo verificar en fuente primaria de NVIDIA en esta búsqueda; tratarla como hipótesis a medir, no como dato.

## 5. Medición end-to-end sin hardware LDAT: PresentMon, PCL Stats, cámara y logs in-game

### Takeaway
Sin LDAT se puede medir casi todo menos el fotón: PresentMon/ETW da cola GPU, present→displayed y huecos; los pings estilo PCL de NVIDIA dan input→present sin SDK completo si el juego emite timestamps propios; y un método de foto con cursor hardware o una cámara lenta cuantifica el retraso en frames del swapchain. Ningún método de software mide solo scanout+respuesta de píxel: hacen falta ~1–4 ms de corrección declarada.

### Cited Findings
- PresentMon (Intel, ETW) expone por frame: `MsBetweenPresents`, `MsInPresentAPI`, `MsUntilDisplayed` (Present→frame mostrado), `MsRenderPresentLatency` (Present→GPU termina), `MsGPULatency` (inicio del frame→la GPU empieza: proxy directo de espera en cola), `MsCPUBusy`/`MsCPUWait`, `MsGPUTime`/`MsGPUWait`/`MsGPUBusy` (burbujas GPU), `Display Latency` (inicio del frame→mostrado), y contadores FPS-Display/FPS-App/FPS-Presents y frames descartados — [Source](https://raw.githubusercontent.com/GameTechDev/PresentMon/main/IntelPresentMon/metrics.csv)
- PresentMon define además `MsClickToPhotonLatency` (click de ratón más temprano que contribuyó al frame → mostrado) y `MsAllInputToPhotonLatency` (cualquier input de teclado/ratón), y `Instrumented Latency` cuando la app instrumenta su inicio — [Source](https://raw.githubusercontent.com/GameTechDev/PresentMon/main/IntelPresentMon/metrics.csv)
- NVIDIA PCL Stats (vía Reflex SDK o plugin UE) emite eventos ETW (`PC_LATENCY_PING`, `SIMULATION_START/END`, `RENDERSUBMIT_START`, `PRESENT_START/END`) con el juego posteándose pings a sí mismo cada 100–300 ms, y calcula PC Latency = media de I2FS (input→simulation start) + FS2P (simulation start→Present) + P2D (Present→flip, el `msUntilDisplayed` de PresentMon); no incluye latencia USB-SW ni scanout de display, y la medición I2FS no es válida por debajo de 10 FPS — [Source](https://developer.nvidia.com/blog/understanding-and-measuring-pc-latency)
- PCL trata los frames descartados en ventana: si el frame etiquetado con el ping no se muestra, el I2FS se extiende sumando los frames descartados hasta el primero mostrado — [Source](https://developer.nvidia.com/blog/understanding-and-measuring-pc-latency)
- FrameView de NVIDIA se apoya en PresentMon para FPS/frametimes y, con PCL Stats integrado, mide PCL en tiempo real sin dispositivos externos — [Source](https://developer.nvidia.com/blog/understanding-and-measuring-pc-latency)
- El método clásico de cámara: una cámara de 1000 FPS resuelve como mínimo 1 ms, el set-up monta ~7.000 USD y ~3 min por medición (cifra del fabricante); el Reflex Latency Analyzer de monitores 360 Hz mide click→cambio de píxel (p. ej. fogueo) sin cámara — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- LDAT es el analizador hardware discreto de NVIDIA: un sensor de luminancia contra la pantalla detecta el cambio visual resultante de un click, con botón/auto-fire propios; TechPowerUp lo usó con el flash-indicator integrado del juego (cuadro blanco que destella al llegar el click a pantalla) para 100 iteraciones por test sin error del operador — [Source](https://developer.nvidia.com/nvidia-latency-display-analysis-tool); [Source](https://www.techpowerup.com/review/nvidia-reflex-review-test-ldat-v2/3.html)
- El tester de Godot usa el método barato equivalente: foto con cámara hardware/HDMI-capture del cursor hardware vs referencia en pantalla a refresco conocido (60 Hz), contando frames de adelanto +1; advierte que la captura por software produce resultados incorrectos y que hay que medir en ventana y fullscreen por separado si no hay direct scanout — [Source](https://github.com/KeyboardDanni/godot-latency-tester)

### Inferences
- Protocolo sin LDAT recomendado (en orden de coste):
  1. **PresentMon CSV** por configuración (mismo escenario reproducible): mirar `MsGPULatency` (¿hay cola?), `MsUntilDisplayed` (¿FIFO/present espera?), `MsGPUWait` (¿burbujas?), `MsCPUWait` (¿dónde duerme la CPU?), diferencia FPS-Presents vs FPS-Display (¿frames descartados?). Con esto se *diagnostica* qué palanca tocar sin medir un solo fotón.
  2. **Logs in-game con timestamps** (`Time.GetTicksUsec()`/Stopwatch en `_Input`, inicio de `_PhysicsProcess`/`_Process`): permiten estimar espera de muestreo = inicio-de-frame − timestamp-del-evento, y correlacionar por QPC con el CSV de PresentMon. Es el sustituto casero del ping PCL: insertar un "ping" sintético cada 100–300 ms y seguir su frame ID.
  3. **Foto/cámara lenta** para el número absoluto de frames de swapchain: a 60 Hz, 1 frame = 16,7 ms; a 240 Hz el método exige cámara ≥240 fps reales o se cuantiza a ±4,2 ms por foto a 240 fps de móvil.
  4. **LDAT/OSLTT** solo si se necesita el click-to-photon de marketing (incluye periférico+scanout+píxel): abrir el hardware (OSLTT es la alternativa open-source tipo LDAT) o alquilarlo; con el software anterior se llega a ±1–2 ms honestos.
- Límites de PresentMon a declarar siempre: ancla en el inicio de frame CPU, no en la pulsación física (salvo métricas instrumentadas/de input, que exigen que el juego emita el evento); "mostrado" = flip/scanout iniciado, faltan procesado del monitor y respuesta de píxel; los ceros en click-to-photon significan "sin dato" (por eso PresentMon 2.x promedia excluyendo ceros); en borderless con caída de frames las marcas se desalinean.
- Para gráfica de frametimes: PresentMon (`FrameTime-Presents`/`-Display`, `MsBetweenDisplayChange`) + CapFrameX o el CSV crudo; la varianza (p95/p99 y outlier count) importa tanto como la media para latencia percibida — la desviación típica publicada por TPU se mantuvo ~5 ms en el escenario GPU-bound incluso con Reflex.

### Gaps
- No se pudo verificar en fuente primaria el comportamiento exacto de PresentMon sobre Vulkan en Windows con el layered-DXGI de NVIDIA (puede añadir ~1 frame y alterar `MsUntilDisplayed`); la discrepancia Godot-tester vs PresentMon deberá medirse en la máquina objetivo.
- La resolución real del método de foto a 240 Hz y el error por rolling-shutter de cámaras de móvil no están cuantificados en las fuentes accesibles; es un método de conteo de frames entero, no de ms sub-frame.
- OSLTT se cita solo como existencia (alternativa open-source estilo LDAT encontrada en resultados); su precisión frente a LDAT no se pudo verificar aquí.

## 6. Checklist transferible a Godot 4.7 C# en RTX 4060 Ti / Vulkan (sin Reflex SDK)

### Takeaway
En Godot C# stock no hay ruta soportada a Reflex/Frame Warp (SDK C++/NVAPI integrado en el motor, con ganchos en muestreo de entrada y Present que el mainloop de Godot no expone a C#). Sí se puede replicar el mecanismo completo con las palancas del propio Godot: modo de presentación, profundidad de cola de frames, sleep antes del input, cap dinámico por debajo del refresco o del techo alcanzable, y driver NVIDIA por-exe — midiéndolo todo con PresentMon.

### Cited Findings
- El Reflex SDK requiere NVAPI y entorno de desarrollo C++, y se integra en el motor (también vía Streamline, que presupone integración gráfica del motor); sus métricas se emiten por etapa del pipeline de la app — [Source](https://developer.nvidia.com/performance-rendering-tools/reflex)
- Godot 4.7: `DisplayServer.VSyncMode` DISABLED/ENABLED/ADAPTIVE/MAILBOX con las semánticas descritas en §3 (ENABLED limita al refresco e ignora `Engine.max_fps`; MAILBOX rinde sin límite y trabaja mejor a ≥2× refresco) — [Source](https://docs.godotengine.org/en/4.7/classes/class_displayserver.html)
- Medido en Godot/Vulkan (RTX 3070, 60 Hz): el peor caso es vsync enabled con queue=2/swapchain=3 layered-DXGI (5 frames); bajar a queue=1/swapchain=2 quita ~1–2 frames; mailbox layered llega a 1 frame; nativo en ventana baja enabled a 2 frames — [Source](https://github.com/KeyboardDanni/godot-latency-tester)
- Reflex equivale a un limitador dinámico que duerme la CPU en el punto correcto y muestrea entrada al final; un limitador manual bien puesto se le acercó a 2,4 ms de media en el peor caso GPU-bound medido (37,4 vs 35,0 ms) — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/); [Source](https://www.techpowerup.com/review/nvidia-reflex-review-test-ldat-v2/3.html)
- Con VRR, −2 FPS bastan y −3 se recomienda para no tocar techo; por debajo de −2 no mejora y puede empeorar a refrescos bajos — [Source](https://blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/5)
- Ultra Low Latency del driver recorta la cola pero no la contrapresión de CPU como el SDK; Prefer Maximum Performance ≈ Boost de relojes — [Source](https://www.nvidia.com/en-us/geforce/news/reflex-low-latency-platform/)
- Estado local observado en este repo (`CaValAim/project.godot`): `window/vsync/vsync_mode=0` (disabled), `run/max_fps=0`, `rendering_device/driver.windows="vulkan"`, Forward Plus, y `input_devices/buffering/agile_event_flushing=true` — es decir, hoy el juego corre uncapped sin vsync y sin cap explícito.

### Inferences
- **Por qué no Reflex desde C#:** el SDK necesita engancharse dentro del bucle del motor en cuatro puntos (antes de muestrear entrada, inicio/fin de simulación, submit, Present) y hablar con NVAPI. En Godot, `_Input()`/`_Process()` de C# corren *después* del flushing de entrada del motor y no bracketean el `vkQueuePresentKHR` interno, que vive en el RenderingDevice C++. Una GDExtension nativa podría abrir parte del camino, pero sin fork del motor seguiría sin el punto de pacing pre-input ni el de pre-present: no es una integración viable en stock 4.7.
- **Checklist de implementación, en orden:**
  1. *Medir la base* (PresentMon, §5) con la configuración actual (vsync disabled, uncapped): registrar `MsGPULatency`, `MsUntilDisplayed`, `MsGPUWait`, varianza de frametime en el escenario más GPU-bound del juego. Si `MsGPULatency` ≈ frametime, hay ~1 frame en cola y poco que ganar; si ≈ 2–3 frametimes, hay 17–50 ms a recuperar según FPS.
  2. *Present mode:* probar MAILBOX si duele el tearing y el render supera 2× refresco; DISABLED (actual) si se prioriza latencia absoluta; evitar ENABLED/FIFO salvo VRR+cap. Reportar con el tester de foto en 60 Hz forzados para contar frames de swapchain en cada modo.
  3. *Profundidad de cola:* localizar y bajar en Godot 4.7 los ajustes de frames-in-flight/imágenes de swapchain (`frame_queue_size`, nº de imágenes) al mínimo estable (1–2). Cada imagen menos = un frametime menos de espera potencial en FIFO y de presión en Present.
  4. *Pacing antes del input:* introducir el sleep/idle al *inicio* del frame, antes de leer ratón (en la práctica de Godot: lo más temprano que el mainloop permita — p. ej. en el primer callback del frame — con spin-corto + yield para no perder precisión de timer de Windows), con objetivo = terminar el envío justo cuando la GPU libera el frame anterior. Nunca dormir tras el submit.
  5. *Cap dinámico:* si hay VRR, cap a `Hz−3` (a 240 Hz: 237; frametime +0,05 ms). Si no hay VRR y la GPU satura, cap al ~90–95 % del FPS medio alcanzable del escenario, ajustado por IPC (media móvil de `MsGPULatency`): el objetivo es vaciar la cola, no recortar throughput.
  6. *Input lo más tarde posible:* aplicar el último delta de ratón en el callback más cercano al render (no solo en `_PhysicsProcess` a tick fijo, cuya espera de muestreo media es medio tick); mantener `agile_event_flushing=true` (ya activo en el proyecto).
  7. *Sin burbujas GPU:* eliminar hitches de CPU a mitad de frame (compilación síncrona de shaders/pipelines, allocations en el hot path); vigilar `MsGPUWait` en PresentMon — una burbuja obliga al pacing a llegar tarde siempre.
  8. *Driver por-exe (documentar/sugerir en la app, no imponer por código):* Low Latency = Ultra; Max Frame Rate = cap de arriba si se usa VRR sin cap in-game; Prefer Maximum Performance solo si la escena es CPU-bound.
  9. *Fullscreen:* probar fullscreen exclusivo vs borderless; en borderless, DWM compone y PresentMon mostrará frames descartados que contaminan I2FS.
  10. *Verificar cada cambio* con la tripleta PresentMon + log de timestamps in-game, y al menos una foto de conteo de frames; cambios <1 ms están bajo el ruido de estos métodos y no deben venderse como mejoras.
- Lo que **no** transfiere: Frame Warp (§2), el Boost de relojes desde dentro del juego (solo vía driver), y las métricas PCL oficiales de NVIDIA (sin marcadores ETW del motor, FrameView reportará solo lo que PresentMon deriva).

### Gaps
- No verificado en Godot 4.7 final: nombres exactos y efecto real de `frame_queue_size`/`swapchain_image_count`, y si `Engine.max_fps` recorta también en modos DISABLED/MAILBOX pese a lo que sugiere la doc ("unlimited regardless of Engine.max_fps"). Todo el checklist asume que hay que confirmarlo empíricamente en el editor antes de diseñar el pacing sobre esas palancas.
- No hay medición publicada de este juego en la RTX 4060 Ti objetivo: los ahorros esperados (eliminar 1–3 frametimes de cola) son extrapolaciones del mecanismo y de mediciones en otros títulos/hardware, hasta que se ejecute el protocolo de §5 en la máquina real.
- El punto exacto de inserción del sleep en el mainloop de Godot C# (qué callback corre antes del flushing de entrada en 4.7) no está documentado en las fuentes consultadas; puede requerir un loop custom o aceptar un punto de inserción ligeramente tardío con parte del beneficio.
