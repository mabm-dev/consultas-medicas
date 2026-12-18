# EII-Chron

Cuadernos personales de Hipoacusia, EPOC y EII-Chron para Windows 10 (versión 2004 o posterior) y Windows 11, en equipos x64.

En el iPhone, la consulta a la IA y la búsqueda de estudios funcionan como app web de pantalla de inicio, con un atajo de voz: está en la carpeta `web/` del repositorio.

## Empezar

1. Abre `EII-Chron.exe`.
2. En **Inicio**, elige **Hipoacusia**, **EPOC** o **EII-Chron**, o pulsa **Añadir enfermedad** para crear un cuaderno con su propio nombre. En **EII-Chron**, prueba **Ver datos de ejemplo** para recorrer la comparativa con datos ficticios.
3. Vuelve a tus datos. Para incorporar un PDF, JPG o PNG de hasta 35 MB, elige **Mis informes → Importar archivo**. Para reunir varias fotos en un informe, elige **Digitalizar fotos**, arrástralas o selecciónalas, gíralas y ordénalas antes de guardar. Admite hasta 24 fotos JPG o PNG por informe, de hasta 35 MB cada una.
4. Abre el informe y pulsa **Leer resultados** para generar propuestas en tu equipo. Selecciona una fila para ver el recorte, corrige el texto y marca las filas que quieres guardar. La fecha propuesta es la de la ficha y también se puede editar.
5. Para importar una transcripción de golpe, usa **Pegar tabla**. Puedes pegar TSV de Excel, Markdown o texto delimitado por punto y coma. Usa las cabeceras **Fecha**, **Marcador**, **Valor**, **Unidad**, **Rango**, **Página** y **Método**. Rango, Página y Método son opcionales. Dentro de un informe, también es opcional Fecha. Puedes usar **AAAA-MM-DD** o **DD/MM/AAAA**.
6. En **Comparar → Dos fechas**, elige dos días de muestra. Para cada marcador verás sus valores, rangos, métodos y laboratorio cuando consten. La diferencia se calcula entre dos valores exactos con la misma unidad y el mismo método documentado. La gráfica agrupa las series por marcador, unidad y método. Los resultados con un límite, como `<5`, se conservan en la lista y en los resúmenes.

Para registrar una prueba cuyo informe aún no te han entregado, usa **Mis informes → Prueba pendiente**. Puedes anotar la fecha prevista y abrir esa misma ficha para adjuntar el archivo o las fotos cuando lleguen. El filtro de estado permite volver más tarde a informes pendientes de revisar.

En **Línea de tiempo**, puedes añadir citas, síntomas, cambios de tratamiento y notas. También aparecen los informes y resultados registrados.

En **I+D**, registra preguntas, población, hallazgos, fecha de revisión y dudas abiertas. Desde la ficha puedes vincular publicaciones de **Avances** y verlas juntas.

## Consulta a la IA

El panel derecho aparece al abrir un cuaderno. Si el equipo no tiene clave propia de OpenRouter (`OPENROUTER_API_KEY`), la app pregunta al servidor propio `eii-salud` por Tailscale (`/api/ia`): la clave, el límite de gasto y el tope de consultas por hora están allí, y en el equipo no hay que configurar nada salvo tener Tailscale con acceso a esa máquina. `EII_SERVIDOR` permite otra dirección. Escribe una pregunta y pulsa la flecha de envío, o pulsa **Dictar** y habla: Windows escribe lo que dices (es el dictado de Windows, Windows + H; la primera vez puede pedir activar el reconocimiento de voz en línea). Debajo de cada respuesta, **Guardar en I+D** la conserva como ficha para releerla o llevarla a la consulta.

Cada enfermedad tiene su propia lista de conversaciones. Las preguntas y respuestas quedan cifradas en el equipo y se conservan al cerrar. Cada envío comparte el texto de la pregunta y el contexto de la conversación seleccionada con OpenRouter. En **Avances → Preguntar a la IA** se prepara un borrador para que pegues el resumen del estudio antes de enviarlo. Los archivos e informes permanecen en el cuaderno. Cada cuaderno indica a la IA de qué enfermedad se trata y para qué sirve el chat (en los cuadernos propios lo redacta la IA al crearlos; se ve y se corrige en **Contexto**), y las respuestas se muestran con títulos, negritas y listas.

**Buscar estudios.** En **I+D → Buscar estudios** puedes escribir en español («cansancio y anemia»): con **Traducir al inglés con la IA** marcado, la IA lo convierte en términos médicos en inglés y añade la enfermedad del cuaderno si no la nombras, porque casi todos los estudios están en inglés. La app busca en Europe PMC (que incluye PubMed) y trae el resumen original de cada estudio, con autores, revista, año y tipo (revisión, ensayo, caso clínico…). Puedes filtrar por revisiones y metaanálisis o por ensayos clínicos. **Preguntar a la IA** abre una conversación nueva con el resumen ya escrito, para que la IA explique el estudio real y no lo invente. **Guardar en I+D** guarda el estudio como ficha con su enlace. Los términos de búsqueda se envían a la IA (para traducirlos) y a Europe PMC (EMBL-EBI); nada del cuaderno sale del equipo.

Al llenar el presupuesto de contexto del panel o alcanzar el límite indicado por el modelo, la conversación se cierra en modo lectura. **Continuar en nueva conversación** abre otro hilo con un resumen local de extractos como punto de partida. El historial permanece disponible en la lista superior.

La exportación ZIP del cuaderno contiene el historial clínico y de investigación. La configuración de OpenRouter y las conversaciones de IA se guardan aparte del ZIP.

**Mi consulta** reúne notas y permite exportar en PDF o texto lo que elijas: resultados, informes, síntomas, citas y cambios de la línea de tiempo, y lo que has leído en I+D. **Marcar lo de los últimos 3 meses** lo selecciona de una vez. El PDF incluye la fecha, el rango y las referencias disponibles al informe y a la página.

La app usa el visor de PDF de Windows y Tesseract para el reconocimiento local en español. También puedes transcribir cualquier resultado a mano. El equipo sanitario interpreta el significado clínico de los resultados.

## Cuaderno compartido con el iPhone

Cuando el equipo pregunta a la IA por el servidor `eii-salud` (no tiene clave propia), los cuadernos de **Hipoacusia**, **EPOC**,
**EII-Chron** y las enfermedades personalizadas se comparten con la app del iPhone a través de ese servidor, donde se guardan cifrados:

- Al abrir un cuaderno, la app se trae lo del servidor (y los documentos que falten). Al guardar, lo guarda en el equipo y
  lo sube. Abajo a la izquierda se ve el estado: «Sincronizado con el servidor», «Guardando…» o «Sin conexión».
- Si otro equipo guardó antes, la app se trae su versión y vuelve a aplicar encima el cambio que acabas de hacer.
- Sin conexión se sigue trabajando en el equipo; lo pendiente se sube al volver a abrir el cuaderno. Si mientras tanto
  cambió también en el servidor, se usa el del servidor y lo de este equipo queda en un ZIP en
  `%LOCALAPPDATA%\EII-Chron\copias-antes-de-sincronizar`, que se recupera con **Restaurar copia**.
- La primera vez, si el servidor no tiene datos de ese cuaderno y el equipo sí, la app pregunta antes de subirlos.
- **Diario** y **Medicación** (en el menú del cuaderno): los mismos datos que se apuntan en el iPhone, con gráficas de
  los últimos 60 días, para ver y editar también desde el PC. Al añadir un medicamento o ponerle fecha de fin se apunta
  en la línea de tiempo. **Mi consulta** incluye la medicación actual y un resumen del diario de las últimas 4 semanas.
- **Restaurar copia** sube lo restaurado al servidor.
- En **Inicio** se combinan las enfermedades guardadas en los equipos y los historiales por cuaderno. También se sincronizan al abrir el cuaderno y tras guardar cambios, sin sondeo periódico. Los borradores y los ajustes de contexto de la IA se quedan en Windows.
- Al borrar una conversación, se elimina en los demás dispositivos cuando vuelven a sincronizar. Si un chat continúa por dos caminos distintos, se conservan ambos hilos. En el servidor, protege las copias de los datos y la clave de cifrado por separado.

## Datos locales

El cuaderno de Crohn conserva sus datos en `%LOCALAPPDATA%\EII-Chron`. Hipoacusia, EPOC y los cuadernos nuevos se guardan en subcarpetas separadas. Todos los cuadernos se cifran con DPAPI para la cuenta de Windows. La copia local se mantiene incluso sin conexión. Los archivos originales permanecen en su ubicación anterior. Los vínculos a las publicaciones y las búsquedas generales abren el navegador.

En **Copias de seguridad → Crear copia**, guarda un ZIP portátil del cuaderno abierto. El ZIP y los resúmenes exportados contienen datos de salud legibles. Guárdalos en un lugar privado. **Restaurar copia** valida los documentos y, tras confirmación, reemplaza el cuaderno del área correspondiente. Las copias creadas con EII-Chron 1.2 pertenecen al área **EII-Chron**.

**Copia automática.** En **Copias de seguridad → Elegir carpeta**, elige un USB o una carpeta de OneDrive. Una vez por semana, al abrir la app, se guarda allí una copia de cada cuaderno con datos (`<cuaderno>-copia-auto-AAAA-MM-DD.zip`) y se conservan las cuatro últimas de cada uno. Si la carpeta no está (el USB desconectado), la app lo indica en esa misma pantalla y lo vuelve a intentar al abrirse. Se recuperan con **Restaurar copia**. Las conversaciones con la IA no se incluyen.

**Letra grande**, arriba a la derecha, agranda toda la aplicación y se recuerda al volver a abrirla.

## Compilar

Con el SDK de .NET 9 en Windows:

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:IncludeAllContentForSelfExtract=true -o outputs
```
