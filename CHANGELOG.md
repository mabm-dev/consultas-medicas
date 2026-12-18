# Registro de cambios

## Windows 1.15.0 y web 1.9.0

- Sincronización de enfermedades personalizadas y conversaciones por cuaderno al abrir y guardar.
- Alta de enfermedades desde el iPhone, continuación con resumen y borrado compartido.
- Conservación de ambas ramas de una conversación si dos dispositivos la continúan por separado.

## iPhone 1.1.0 · 30 de noviembre de 2026

- Importación de PDF, imágenes y archivos de texto desde Archivos. Selección de fotos desde la fototeca y captura con la cámara.
- Guardado de fragmentos de internet con título, fecha y enlace opcional a la fuente.
- Cuadernos, comparativas, OCR local, línea de tiempo e investigación.
- Disponibilidad como proyecto nativo de iOS. La instalación requiere firmar un archivo IPA.

## Web 1.8.0 · 2 de diciembre de 2026

- **Segundo aviso** de la medicación: si a los 30 minutos no se ha marcado «Tomada», el iPhone vuelve a avisar una vez.
- **Funciona sin conexión**: el cuaderno y las marcas de «Tomada» se guardan también en el iPhone y se suben solos al volver la conexión, mezclados con lo que se haya guardado desde Windows. Las fotos y los PDF siguen necesitando conexión.
- Si otro equipo guardó antes, el cambio se mezcla y se sube solo, sin pedir que se repita.

## Web 1.7.0 · 1 de diciembre de 2026

- El **atajo de voz** conoce lo apuntado: medicación, tomas de hoy, próximas citas, resultados y diario.
- **Comparar dos fechas** en Resultados, con las reglas de Windows (misma unidad y método; sin método en ninguno de los dos, se resta con aviso). Campo opcional «Método o laboratorio».
- Las marcas de «Tomada» se guardan en el servidor (sin conexión, en el teléfono).
- **Resumen semanal** por Matrix cada domingo a las 20:00: tomas, diario y citas de la semana siguiente.

## Windows 1.14.0 · 1 de diciembre de 2026

- Apartados **Diario** y **Medicación** en el cuaderno: ver y editar desde el PC lo que se apunta en el iPhone, con gráficas de los últimos 60 días.
- Los datos de ejemplo incluyen un diario y medicación ficticios.

## Web 1.6.0 · 1 de diciembre de 2026

- Pantalla **Hoy**, la primera al abrir: medicación de hoy de todos los cuadernos con «Tomada», «Apuntar cómo estoy hoy», próximas citas y accesos rápidos a preguntar, foto de un informe, preparar la consulta y medicación.

## Web 1.5.0 · 1 de diciembre de 2026

- **Diario** en el iPhone: cada día, dolor, deposiciones, sangre, cansancio y ánimo, con gráficas de los últimos 30 días.
- **Medicación**: lo que se toma, la dosis y las horas; al empezar o dejar un medicamento se apunta en la línea de tiempo.
- **Recordatorios** en el iPhone: aviso a la hora de cada toma y de las citas (la víspera a las 19:00 y el mismo día a las 9:00).
- La IA y **Mi consulta** tienen en cuenta la medicación actual y el diario de las últimas semanas.
- Si guarda una versión antigua de Windows, el servidor conserva el diario y la medicación.

## Windows 1.13.0 · 1 de diciembre de 2026

- Conserva el diario y la medicación que se apuntan en el iPhone al sincronizar, y los añade a **Mi consulta** (medicación actual y resumen del diario de las últimas 4 semanas).

## Web 1.4.0 · 1 de diciembre de 2026

- **I+D** en el iPhone: ver, crear, editar y borrar fichas (las mismas que en Windows), y **Guardar en I+D** desde Estudios y desde cada respuesta de la IA.
- **Mi consulta** en el iPhone: preguntas y notas, elegir qué llevar (resultados, informes, anotaciones y lecturas), «Marcar lo de los últimos 3 meses» y **Compartir PDF** o texto. El PDF lo genera el servidor con el diseño del de Windows.
- El servidor comprueba también las fichas de I+D al guardar el cuaderno.

## Windows 1.12.0 · 1 de diciembre de 2026

- Los cuadernos de Hipoacusia, EPOC y EII-Chron se comparten con el iPhone a través del servidor `eii-salud` cuando el equipo usa ese servidor para la IA: se traen al abrir y se suben al guardar, sin pisar los cambios de otro equipo.
- Sin conexión se trabaja en el equipo y se sube después; si los dos lados cambiaron, se usa el del servidor y lo del equipo queda en un ZIP de seguridad.
- La primera vez, la app pregunta antes de subir los datos de un equipo a un cuaderno vacío del servidor.

## Web 1.3.0 · 1 de diciembre de 2026

- Pestaña **Cuaderno** en el iPhone: resultados con gráfica, informes con foto o PDF y línea de tiempo, por cuaderno.
- Se guarda cifrado (AES-GCM) en el servidor, en el formato del cuaderno de Windows, con control de versiones para no pisar cambios de otro equipo.
- **Tener en cuenta mis datos del cuaderno** al preguntar a la IA.

## Web 1.2.0 · 1 de diciembre de 2026

- **Contexto %** en cada conversación, como en Windows, con aviso al 90 % y al llenarse.
- **Escuchar** más fiable en el iPhone: lee frase a frase y avisa de que el modo silencio deja la lectura muda.

## Windows 1.11.0 · 1 de diciembre de 2026

- Si el equipo no tiene clave propia de OpenRouter, la consulta a la IA va por el servidor propio `eii-salud` (Tailscale): la clave y el límite de gasto están en un solo sitio. Si no conecta, la app pide comprobar Tailscale.

## Web 1.1.0 · 1 de diciembre de 2026

- **Escuchar** y **Enviar** en cada respuesta, y botones **A− / A+** para el tamaño de la letra.
- Pasarela `/api/ia` para la app de Windows, con el modelo y los ajustes baratos fijados en el servidor.
- Aviso diario por Matrix si el servicio no responde, Tailscale no lo publica o la clave de OpenRouter falla o se queda sin margen.

## Repositorio · 1 de diciembre de 2026

- Se retira el proyecto nativo de iPhone (`app/ios`). En el iPhone se usa la app web de `web/` con su atajo de voz. La última versión nativa (iPhone 1.1.0) sigue en el historial de git.

## Web 1.0.0 · 1 de diciembre de 2026

- Consulta a la IA para el iPhone como app web de pantalla de inicio: chat por cuaderno (EII-Chron, EPOC, Hipoacusia) con respuestas con formato y conversaciones guardadas en el teléfono.
- Búsqueda de estudios en Europe PMC escribiendo en español, con **Explícamelo** para cada estudio.
- La clave de OpenRouter vive solo en el servidor; se publica dentro de Tailscale con HTTPS. Límite de 60 llamadas a la IA por hora.
- Atajo de voz para la app Atajos (`/api/rapida`): pregunta dictada, respuesta corta en texto llano. Guía en `web/ATAJO.md`.

## Windows 1.10.0 · 1 de diciembre de 2026

- **Copia automática:** una vez por semana, al abrir la app, guarda una copia de cada cuaderno en la carpeta elegida (un USB u OneDrive) y conserva las cuatro últimas. Si la carpeta no está, lo avisa en Copias de seguridad.
- **Búsqueda de estudios en español:** la IA traduce lo que escribes a términos médicos en inglés antes de buscar en Europe PMC, y la app muestra cómo lo ha buscado. Se puede desactivar.
- **Guardar en I+D:** desde cada estudio encontrado y debajo de cada respuesta de la IA.
- **Mi consulta:** el resumen puede incluir los síntomas, citas y cambios de la línea de tiempo y lo leído en I+D; botón para marcar lo de los últimos 3 meses.
- **Letra grande** para toda la aplicación y **Dictar** (dictado de Windows) en el chat, en las notas de la consulta y en la línea de tiempo.
- El menú lateral es algo más ancho: «Copias de seguridad» ya no sale cortado.

## Windows 1.9.0 · 30 de noviembre de 2026

- Se retira el «Análisis a fondo»: todas las preguntas usan el modo normal.
- Si se acaba el saldo, se alcanza el límite de gasto o la clave deja de valer, la app dice «La IA no está disponible ahora mismo. Consulta con el administrador.»
- La app ya no muestra precios.

## Windows 1.8.0 · 30 de noviembre de 2026

- Cada enfermedad nueva tiene su propio contexto para la IA. Al crear un cuaderno, la IA redacta en segundo plano de qué enfermedad se trata, qué pruebas se siguen, qué temas de investigación interesan y con qué especialistas; los cuadernos creados antes lo generan en su primera consulta.
- Botón **Contexto** en la Consulta a la IA para ver, corregir o volver a generar ese texto. Se guarda cifrado en el equipo (`ai-briefs.dat`).

## Windows 1.7.0 · 30 de noviembre de 2026

- Las respuestas de la IA se ven con formato: títulos, **negritas**, viñetas, listas numeradas y código. Antes las negritas salían como comillas.
- Cada cuaderno le dice a la IA de qué enfermedad hablamos y para qué sirve el chat (Hipoacusia, EPOC, EII-Chron y los cuadernos propios con su nombre).

## Windows 1.6.1 · 30 de noviembre de 2026

- Corrige los resúmenes de Europe PMC: un «P<0.017» se tomaba por una etiqueta HTML y se perdía el texto hasta la siguiente, con frases y datos cortados. Ahora llega el resumen completo.
- Las respuestas normales pueden ocupar hasta 4.000 tokens (antes 2.400, que se quedaban cortos al contar el razonamiento). Si el modelo llega al límite, la respuesta lo dice en lugar de acabar a media frase.
- El borrador de un estudio aclara que el resumen completo va incluido, para que la IA no pida abrir el enlace.

## Windows 1.6.0 · 30 de noviembre de 2026

- Búsqueda de estudios en I+D con Europe PMC (incluye PubMed): resumen original, autores, revista, año y tipo de estudio, con filtros por revisiones y metaanálisis o ensayos clínicos.
- «Preguntar a la IA» desde un estudio abre una conversación nueva con su resumen real, para que la IA no invente datos ni citas.
- Casilla «Análisis a fondo» para una sola pregunta: más razonamiento (diseño, muestra, sesgos y nivel de evidencia) y respuestas más largas.

## Windows 1.5.2 · 30 de noviembre de 2026

- La Consulta a la IA pide un razonamiento corto (`reasoning.effort = low`). El razonamiento se cobra como salida; `low` abarata cada respuesta y conserva algo de análisis para leer estudios.

## Windows 1.5.1 · 30 de noviembre de 2026

- Consulta a la IA con DeepSeek V4.1 Flash en lugar del enrutador automático de OpenRouter, que podía elegir modelos caros en cada pregunta. Las configuraciones guardadas con `openrouter/auto` pasan solas al nuevo modelo.
- Cada consulta pide primero el proveedor más barato del modelo y pasa al siguiente por precio si falla.

## Windows 1.5.0 · 30 de noviembre de 2026

- Portada con Hipoacusia, EPOC, EII-Chron y creación de cuadernos propios.
- Panel de IA dentro de cada cuaderno, con conversaciones cifradas por enfermedad.
- Importación de informes y fotos, OCR, comparativas, línea de tiempo, I+D y resumen imprimible.
- Copias ZIP del cuaderno. El ejecutable se distribuye como descarga de la versión de Windows.
