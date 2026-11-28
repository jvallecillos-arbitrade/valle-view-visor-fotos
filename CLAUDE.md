# ValleView

App de escritorio para Windows (WinForms, C#) para ver fotos, anotarlas e imprimirlas con recorte, tamaño exacto y posición en el papel. Interfaz en español.

## Compilar

```
build.cmd
```

Usa el compilador `csc.exe` de .NET Framework 4.x que trae Windows (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319`). No hace falta instalar ningún SDK. Genera `bin\ValleView.exe` (un único archivo) y, si falta, crea `app.ico` con `tools\MakeIcon.cs`.

**Importante:** ese compilador solo admite **C# 5**. No uses interpolación `$""`, `?.`, `nameof`, propiedades con `=>` ni inicializadores de propiedades automáticas.

## Instalar / actualizar en el equipo

```
bin\ValleView.exe /install
```

Instala solo para el usuario actual, sin permisos de administrador, en `%LOCALAPPDATA%\Programs\ValleView`. Crea accesos directos en el menú Inicio y el escritorio y registra la app en «Abrir con», en Aplicaciones predeterminadas y en el menú contextual («Imprimir con ValleView»), además de crear la entrada de desinstalación. La app instalada debe estar cerrada al actualizar. `/uninstall` la desinstala.

La app se llamaba antes «Visor de Fotos». Al instalar se retiran los accesos directos, el registro y la carpeta `Programs\VisorFotos` de esa versión. Se conserva a propósito el ProgId `VisorFotos.Imagen` para no perder la asociación si ya era el visor predeterminado, y el espacio de nombres del código sigue siendo `VisorFotos`.

## Probar sin intervención

Con la variable `VISOR_TEST=<carpeta>` la app abre la foto que reciba como argumento, toma capturas de la ventana principal, las anotaciones, el zoom, la ventana de impresión y el recorte, guarda una copia girada y se cierra. Con `VISOR_TEST_PDF=1` también imprime a «Microsoft Print to PDF». Hay que revisar las PNG y el PDF generados. Ver `Tests` en `src/Program.cs`.

## Estructura

- `src/MainForm.cs`: ventana principal, barra de herramientas, navegación entre fotos de la carpeta (con precarga), guardar y atajos de teclado. Tres vistas (`ViewMode`): básica (barra agrupada, estilo «Grafito»), estudio (columna de herramientas, panel derecho y miniaturas) e inmersiva (barras flotantes que se ocultan solas; también se usa en pantalla completa). La app siempre abre en la vista guardada en `view.start` (por defecto, básica); se cambia en ⋯ › Configuración.
- `src/ImageCanvas.cs`: lienzo con zoom y desplazamiento, herramientas de anotación, deshacer y rehacer, giro.
- `src/Overlay.cs`: botones y barras dibujados sobre la foto (flechas y barras de la vista inmersiva).
- `src/StudioPanels.cs`: panel derecho y tira de miniaturas de la vista estudio. Las miniaturas salen de Windows (IShellItemImageFactory) en un hilo aparte.
- `src/Annotations.cs`: tipos de anotación. Sus coordenadas están en píxeles de la imagen.
- `src/PrintForm.cs`: diálogo de impresión y `PagePreview`. Trabaja en milímetros. Al imprimir se resta el desplazamiento físico de la impresora (GetDeviceCaps PHYSICALOFFSET) para que la posición sea exacta desde el borde del papel.
- `src/CropForm.cs`: recorte con proporciones fijas.
- `src/ImageIO.cs`: carga con GDI+ y, como alternativa, WIC (WebP, HEIC…), orientación EXIF y guardado.
- `src/Installer.cs`: registro en Windows.
- `src/Theme.cs`: tema oscuro e iconos de la fuente Segoe Fluent Icons.
- `src/Settings.cs`: preferencias guardadas en `%APPDATA%\ValleView\config.txt` (si no existe, lee el de `%APPDATA%\VisorFotos`).

## Notas

- El antivirus del equipo de trabajo borró scripts `.ps1` creados en el proyecto. Por eso la compilación usa `.cmd`.
