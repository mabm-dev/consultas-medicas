# EII-Chron web: la consulta a la IA en el iPhone

Una app web que se instala en la pantalla de inicio del iPhone y se abre como cualquier otra app. Se abre en **Hoy**: las tomas de hoy de todos los cuadernos con «Tomada» (la marca se queda en el teléfono), el diario de hoy, las próximas citas y accesos rápidos. Además tiene tres pestañas:

- **Preguntar:** chat con la IA, con el contexto del cuaderno elegido (EII-Chron, EPOC o Hipoacusia), respuestas con formato y conversaciones anteriores. Cada respuesta tiene **Escuchar** (la lee en voz alta) y **Enviar** (menú de compartir del iPhone, por ejemplo WhatsApp). **A− / A+** cambian el tamaño de la letra. Para dictar se usa el micrófono del teclado del iPhone.
- **Estudios:** búsqueda en Europe PMC (incluye PubMed) escribiendo en español. La IA traduce la búsqueda a términos médicos en inglés; **Explícamelo** abre una conversación nueva con el resumen original del estudio.

- **Cuaderno:** resultados con gráfica (calprotectina, ferritina…), **diario** de cada día (dolor, deposiciones, sangre, cansancio y ánimo, con gráficas), **medicación** (con horas de toma y avisos), informes con foto o PDF, línea de tiempo (síntomas, citas, tratamiento, notas), **I+D** (fichas de investigación, las mismas que en Windows) y **Mi consulta** (preguntas para el médico, elegir qué llevar con «Marcar lo de los últimos 3 meses» y **Compartir PDF** o texto con el menú de compartir del iPhone), por cuaderno. **Guardar en I+D** está también en cada estudio de **Estudios** y debajo de cada respuesta de la IA. Se guarda cifrado en el servidor, en el mismo formato que el cuaderno de Windows. En **Preguntar**, la casilla **Tener en cuenta mis datos del cuaderno** envía a la IA un resumen de lo apuntado (lo más reciente).

En el teléfono no hay que configurar nada: ni clave ni ajustes.

También hay un **atajo de voz** con su propio icono, para preguntar hablando sin abrir la app: mira [ATAJO.md](ATAJO.md). El atajo conoce lo apuntado en los cuadernos (medicación, tomas de hoy, citas, resultados y diario), así que responde a «¿qué me toca tomar hoy?» o «¿cuándo es mi próxima cita?».

## Cómo funciona

```
iPhone (Safari, app en la pantalla de inicio)
   │  HTTPS dentro de Tailscale (no está abierto a internet)
   ▼
tailscale serve ──► servidor.py en 127.0.0.1:8095 ──► OpenRouter (con la clave)
                                                   └─► Europe PMC
```

- La **clave de OpenRouter** está solo en el servidor (`/etc/eii-chron-web.env`, permisos 600). El teléfono nunca la recibe.
- El servidor guarda cifrados el catálogo de enfermedades y los chats por cuaderno. El iPhone conserva una copia en el almacenamiento local del navegador. La sincronización se hace al abrir o recuperar la app, cambiar de cuaderno, guardar o recuperar la conexión. Un dispositivo que ya estaba abierto recibe las novedades al volver a sincronizar.
- Pulsa **+ Enfermedad** con conexión para añadir un cuaderno. Los nombres equivalentes se unifican. **Anteriores** muestra los chats de ese cuaderno. Al borrar un chat se propaga el borrado. Las respuestas simultáneas incompatibles se guardan en hilos separados.
- La instalación es personal. Solo deben acceder tus dispositivos autorizados por Tailscale. El servidor puede descifrar los datos con su clave. Las conversaciones anteriores del iPhone se incorporan al abrir la app actualizada.
- Usa los mismos ajustes que la app de Windows: modelo `deepseek/deepseek-v4.1-flash-1017`, el proveedor más barato (`provider.sort = price`), razonamiento corto, 4.000 tokens de salida y el mismo contexto por cuaderno.
- Admite como mucho 60 llamadas a la IA por hora (`EII_MAX_POR_HORA`), para que un fallo no dispare el gasto. Si la clave deja de valer o se acaba el saldo, la app dice «Consulta con el administrador».
- Conviene que la clave sea **solo para esta app** y tenga un límite de gasto en OpenRouter.

## Recordatorios

En **Cuaderno → Medicación → Activar avisos** el iPhone se suscribe a notificaciones (hace falta abrir la app desde su
icono de la pantalla de inicio e iOS 16.4 o posterior). El servidor (`avisos.py`) revisa cada medio minuto y manda,
una sola vez cada uno: la hora de cada toma de los medicamentos con «Avisarme», y las citas de la línea de tiempo la
víspera a las 19:00 y el mismo día a las 9:00 (hora de Madrid). Si a los 30 minutos de una toma no se ha pulsado
«Tomada» en la pantalla «Hoy», se manda un segundo aviso, también una sola vez. Las notificaciones van cifradas (Web Push, RFC 8291 y
8292) por el servicio de Apple; las claves VAPID y las suscripciones están en `/var/lib/eii-chron-web`.

## Resumen semanal

Cada domingo a las 20:00 (hora de Madrid) `resumen.py` (`eii-chron-resumen.timer`) manda a la sala de Matrix del aviso
diario un resumen de la semana: tomas marcadas como «Tomada» frente a las previstas, el diario (días apuntados, dolor,
deposiciones, días con sangre, cansancio) y las citas de los próximos 7 días. Las marcas de «Tomada» se guardan en el
servidor (`tomas.json`, solo identificadores y horas) para poder contarlas. Para verlo sin enviarlo:
`python3 resumen.py --mostrar` (con las variables de `/etc/eii-chron-web.env`).

## El cuaderno en el servidor

Se guarda en `/var/lib/eii-chron-web/<cuaderno>/` (`cuaderno.bin` y `documentos/*.bin`), cifrado con AES-GCM y la clave
`EII_CLAVE_DATOS` de `/etc/eii-chron-web.env`, que `instalar.sh` crea la primera vez. **Sin esa clave el cuaderno no se
puede leer:** guarda una copia de ese fichero en un sitio seguro y haz copias del contenedor (por ejemplo, una copia
programada de Proxmox), que incluyen los datos y la clave. Cada guardado lleva la versión leída: si otro equipo guardó
antes, se rechaza (409) en vez de pisarlo, y el teléfono mezcla su cambio con lo del servidor y lo vuelve a subir. Las
fotos se reducen en el teléfono a JPEG de 2.400 px.

**Sin conexión** (`static/sinconexion.js`): el teléfono guarda una copia de cada cuaderno (y de las marcas de «Tomada»)
en su almacenamiento. Sin conexión con el servidor se ve esa copia y lo que se apunte queda pendiente; al volver la
conexión (o al abrir la app) se sube solo, mezclado con lo que otro equipo haya guardado entretanto: lo añadido o
cambiado en el teléfono gana, lo borrado en el teléfono se borra y lo demás queda como esté en el servidor. Las fotos y
los PDF de los informes sí necesitan conexión.

La app de Windows (1.12.0 o posterior) usa este mismo cuaderno cuando pregunta a la IA por el servidor: se trae al
abrir y sube al guardar. Las pruebas de esa sincronización contra este servidor: `python demo_local.py` (con
`EII_PUERTO=8097`) y `EII-Chron.exe --verify-sync http://127.0.0.1:8097` (compilación Debug).

## Pasarela para la app de Windows

La app de Windows, si el equipo no tiene clave propia, pregunta por `/api/ia`. Acepta el mismo cuerpo que mandaría a
OpenRouter, pero solo usa los mensajes: el modelo, el proveedor barato, el razonamiento, los 4.000 tokens y la clave los
pone el servidor, y cuenta para el mismo tope por hora. Devuelve la respuesta de OpenRouter tal cual.

## Aviso diario por Matrix

`aviso.py` se ejecuta cada mañana (`eii-chron-aviso.timer`). Comprueba que el servicio responde, que Tailscale lo
publica y que la clave de OpenRouter vale y le queda más del 20 % de su límite (consulta `GET /api/v1/key`, que no
gasta). Si algo falla, envía un mensaje a una sala de Matrix. Para activarlo, crea `/etc/eii-chron-aviso.env`
(permisos 600) con:

```
MATRIX_URL=https://tu-servidor-matrix
MATRIX_TOKEN=token-de-acceso-de-un-usuario-bot
MATRIX_SALA=!idDeLaSala:tu-servidor
```

Lo más sencillo: crea el usuario del bot en Matrix y ejecuta `python3 configurar_matrix.py` como root en el contenedor; inicia sesión como el bot, crea la sala «Avisos salud», te invita y guarda este fichero sin mostrar el token. Si lo haces a mano, el bot debe estar dentro de la sala. Para probarlo: `sudo -u eii-web env $(cat /etc/eii-chron-web.env /etc/eii-chron-aviso.env | xargs) python3 /opt/eii-chron-web/aviso.py --prueba`,
o más sencillo, `systemctl start eii-chron-aviso` y `journalctl -u eii-chron-aviso -n 5`. Sin Matrix configurado, el
resultado solo queda en el registro.

## Instalación (contenedor LXC con Debian 12)

1. Crea un contenedor pequeño (1 núcleo, 256 MB, 2 GB de disco, sin privilegios) y entra en él como root.
2. Instala Tailscale en modo de red de usuario (no necesita `/dev/net/tun` en el contenedor):

   ```sh
   apt-get update && apt-get install -y curl git python3
   curl -fsSL https://tailscale.com/install.sh | sh
   echo 'FLAGS="--tun=userspace-networking"' >> /etc/default/tailscaled
   systemctl restart tailscaled
   tailscale up --hostname=eii-salud
   ```

   `tailscale up` muestra un enlace para dar de alta la máquina en tu red.
3. Copia la carpeta `web/` del repositorio al contenedor y ejecuta `sh instalar.sh` dentro de ella. Te pedirá la clave de OpenRouter y dejará el servicio funcionando y publicado con HTTPS en `https://eii-salud.<tu-red>.ts.net`.
   La primera vez, Tailscale puede pedirte que actives HTTPS para tu red: lo indica con un enlace.

Para actualizar, copia la nueva carpeta `web/` y vuelve a ejecutar `sh instalar.sh`. La clave se conserva.

## Darle acceso a otra persona sin abrirle tu red

En la consola de Tailscale, en **Machines**, abre `eii-salud` y elige **Share**. Envía la invitación al correo con el que esa persona entrará en Tailscale. Así solo ve esta máquina, no el resto de tus equipos.

En su iPhone:

1. Instala **Tailscale** desde el App Store, entra con su cuenta y acepta la invitación. En los ajustes de Tailscale, activa **VPN On Demand** para que se conecte solo.
2. Abre `https://eii-salud.<tu-red>.ts.net` en **Safari**, pulsa **Compartir → Añadir a pantalla de inicio**.

Desde ahí se abre con su icono, como cualquier app.

## Probar sin clave

```sh
python demo_local.py              # http://127.0.0.1:8096, con la IA y Europe PMC simulados
python -m unittest -v test_servidor test_aviso test_cuaderno
python iconos.py                  # vuelve a dibujar los iconos
```
