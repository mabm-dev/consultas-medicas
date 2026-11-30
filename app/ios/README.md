# EII-Chron para iPhone

Proyecto nativo de iOS en C# con UIKit. Windows conserva su propio proyecto y su ejecutable. Ambos comparten las reglas de comparación y el tratamiento de resultados como `<5`.

## Funciones incluidas

- Portada con Hipoacusia, EPOC, EII-Chron y cuadernos personalizados.
- Captura de fotografías, selección en la fototeca e importación de PDF, imágenes y textos desde Archivos.
- Recortes de internet pegados a mano, con título, fecha y enlace opcional. Visor de imágenes y PDF y reconocimiento local con Vision.
- Edición y pegado de resultados con revisión, gráficas por método, comparación de fechas y línea de tiempo.
- Avances e I+D, preguntas para consulta y resumen compartible en texto.
- Exportación manual de copias y consulta del espacio ocupado.

El chat de OpenRouter sigue disponible en Windows. La conexión móvil queda pendiente de un mecanismo seguro de autorización. El paquete de código contiene únicamente fuentes y materiales públicos.

## Compilación e instalación

El proyecto apunta a `net9.0-ios` e iOS 15 o posterior. Usa un Mac con Xcode y una versión instalada del workload iOS compatible con tu versión de Xcode. Para instalar en un iPhone, configura una identidad de desarrollo de Apple y un perfil de aprovisionamiento para el identificador del proyecto, o cambia el identificador por uno que pertenezca a tu equipo de Apple.

Desde la raíz del código:

```sh
dotnet workload restore ios/App/EiiChron.iOS.csproj
dotnet build ios/App/EiiChron.iOS.csproj -f net9.0-ios -r ios-arm64 \
  -p:CodesignKey="Apple Development: ..." -p:CodesignProvision="..."
```

Para generar un archivo IPA con un certificado y perfil válidos:

```sh
dotnet publish ios/App/EiiChron.iOS.csproj -c Release -f net9.0-ios -r ios-arm64 \
  -p:BuildIpa=true -p:CodesignKey="Apple Development: ..." -p:CodesignProvision="..."
```

Las comprobaciones del código compartido se pueden ejecutar desde Windows o macOS con `dotnet run --project ios/Verify/EiiChron.VerifyMobile.csproj`.

## Añadir contenido desde el iPhone

Abre un cuaderno y pulsa **Mis informes**. Usa **Importar desde Archivos** para seleccionar un PDF, un TXT o fotos guardadas. Usa **Elegir fotos** para abrir tu fototeca o **Fotografiar informe** para usar la cámara. Para un artículo o fragmento web, selecciona **Pegar texto de internet** y añade el enlace si quieres volver a la fuente original.

Los datos internos en iPhone se cifran con AES-GCM y la clave se guarda en el llavero. **Almacenamiento local** muestra cuánto ocupan los cuadernos, incluidos sus adjuntos. Puedes exportar una copia ZIP del cuaderno para guardarla en un lugar privado.
