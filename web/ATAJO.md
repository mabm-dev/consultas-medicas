# Atajo de voz «Consulta de salud»

Un atajo de la app **Atajos** del iPhone, con su propio icono: se toca (o se dice «Oye Siri, consulta de salud»), se hace la
pregunta en voz alta y la respuesta aparece en pantalla, corta y sin formato. Usa el mismo servidor que la app web, así que
no hay clave ni nada que configurar en el teléfono. Para ver conversaciones anteriores o buscar estudios, la app web.

Apple no deja importar atajos creados fuera de un iPhone o un Mac, así que se crea a mano una vez (unos 3 minutos) y
después se comparte con un enlace de iCloud.

## Crearlo

Necesitas la dirección del servidor, por ejemplo `https://eii-salud.<tu-red>.ts.net`, y Tailscale conectado en el iPhone.

1. Abre **Atajos** y pulsa **+** (arriba a la derecha). Arriba, toca el nombre y llámalo **Consulta de salud**.
2. **Añadir acción** → busca **Dictar texto**. Pulsa la flecha de la acción y elige **Idioma: Español (España)** y
   **Dejar de escuchar: Tras una pausa**.
3. Busca y añade **Obtener contenido de la URL**:
   - En la URL escribe `https://eii-salud.<tu-red>.ts.net/api/rapida`.
   - Pulsa la flecha para ver más opciones: **Método: POST**, **Cuerpo de la solicitud: JSON**.
   - **Añadir nuevo campo → Texto**: clave `pregunta`; en el valor, mantén pulsado y elige la variable **Texto dictado**.
   - No hace falta indicar el cuaderno: la IA deduce por la pregunta si es del Crohn, de la EPOC o de la audición.
     Si quieres fijar uno, añade otro campo de texto con clave `area` y valor `eii-chron`, `epoc` o `hipoacusia` (solo uno).
4. Busca y añade **Mostrar contenido** (en otras versiones, **Mostrar resultado**). Debe mostrar **Contenido de la URL**; si no, tócalo y elige esa variable. Otra opción es **Mostrar alerta**, que enseña la respuesta en una ventana con «OK».
5. Opcional: si quieres que además lo lea en voz alta, añade antes **Leer texto** (en algunas versiones se llama
   **Hablar texto**) con **Contenido de la URL**.
6. Pulsa **OK**.

Para probarlo, tócalo en la lista de Atajos: pedirá permiso la primera vez para usar el micrófono y para conectarse con
tu servidor. Acepta los dos (**Permitir siempre**).

## Icono en la pantalla de inicio

Mantén pulsado el atajo → **Detalles** (o la flecha junto al nombre) → **Añadir a pantalla de inicio**. Ahí puedes elegir
el color y el símbolo del icono (por ejemplo, el de la cruz o el del bocadillo) y el nombre que aparece debajo.

Siri lo abre con su nombre: «Oye Siri, consulta de salud».

## Pasarlo a otro iPhone

En Atajos, mantén pulsado el atajo → **Compartir** → **Copiar enlace de iCloud** y envíalo por mensaje. En el otro iPhone
se abre el enlace, se pulsa **Añadir atajo** y después **Añadir a pantalla de inicio** como arriba. La primera vez que se
usa también pide los dos permisos.

Ese iPhone necesita Tailscale con acceso a la máquina del servidor y **VPN On Demand** activado (mira README.md).

## Si algo falla

- **«No se ha podido conectar con el servidor»:** Tailscale no está conectado en ese iPhone.
- **«La IA no está disponible ahora mismo. Consulta con el administrador.»:** la clave de OpenRouter ya no vale, se ha
  acabado el saldo o se ha llegado al límite de gasto.
- **«No he entendido la pregunta»:** el dictado no recogió nada; vuelve a intentarlo hablando tras el pitido.
