# ValleView

App de escritorio para Windows (WinForms, C#) para ver fotos, anotarlas e imprimirlas con recorte, tamaÃ±o exacto y posiciÃ³n en el papel. Interfaz en espaÃ±ol.

## Compilar

```
build.cmd
```

Usa el compilador `csc.exe` de .NET Framework 4.x que trae Windows (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319`). No hace falta instalar ningÃºn SDK. Genera `bin\ValleView.exe` (un Ãºnico archivo) y, si falta, crea `app.ico` con `tools\MakeIcon.cs`.

**Importante:** ese compilador solo admite **C# 5**. No uses interpolaciÃ³n `$""`, `?.`, `nameof`, propiedades con `=>` ni inicializadores de propiedades automÃ¡ticas.

## Instalar / actualizar en el equipo

```
bin\ValleView.exe /install
```

Instala solo para el usuario actual, sin permisos de administrador, en `%LOCALAPPDATA%\Programs\ValleView`. Crea accesos directos en el menÃº Inicio y el escritorio y registra la app en Â«Abrir conÂ», en Aplicaciones predeterminadas y en el menÃº contextual (Â«Imprimir con ValleViewÂ»), ademÃ¡s de crear la entrada de desinstalaciÃ³n. La app instalada debe estar cerrada al actualizar. `/uninstall` la desinstala.

La app se llamaba antes Â«Visor de FotosÂ». Al instalar se retiran los accesos directos, el registro y la carpeta `Programs\VisorFotos` de esa versiÃ³n. Se conserva a propÃ³sito el ProgId `VisorFotos.Imagen` para no perder la asociaciÃ³n si ya era el visor predeterminado, y el espacio de nombres del cÃ³digo sigue siendo `VisorFotos`.

## Probar sin intervenciÃ³n

Con la variable `VISOR_TEST=<carpeta>` la app abre la foto que reciba como argumento, toma capturas de la ventana principal, las anotaciones, el zoom, la ventana de impresiÃ³n y el recorte, guarda una copia girada y se cierra. Con `VISOR_TEST_PDF=1` tambiÃ©n imprime a Â«Microsoft Print to PDFÂ». Hay que revisar las PNG y el PDF generados. Ver `Tests` en `src/Program.cs`.

## Estructura

- `src/MainForm.cs`: ventana principal, barra de herramientas, navegaciÃ³n entre fotos de la carpeta (con precarga), guardar y atajos de teclado. Tres vistas (`ViewMode`): bÃ¡sica (barra agrupada, estilo Â«GrafitoÂ»), estudio (columna de herramientas, panel derecho y miniaturas) e inmersiva (barras flotantes que se ocultan solas; tambiÃ©n se usa en pantalla completa). La app siempre abre en la vista guardada en `view.start` (por defecto, bÃ¡sica); se cambia en â‹¯ â€º ConfiguraciÃ³n.
- `src/ImageCanvas.cs`: lienzo con zoom y desplazamiento, herramientas de anotaciÃ³n, deshacer y rehacer, giro.
- `src/Overlay.cs`: botones y barras dibujados sobre la foto (flechas y barras de la vista inmersiva).
- `src/StudioPanels.cs`: panel derecho y tira de miniaturas de la vista estudio. Las miniaturas salen de Windows (IShellItemImageFactory) en un hilo aparte.
- `src/Annotations.cs`: tipos de anotaciÃ³n. Sus coordenadas estÃ¡n en pÃ­xeles de la imagen.
- `src/PrintForm.cs`: diÃ¡logo de impresiÃ³n y `PagePreview`. Trabaja en milÃ­metros. Al imprimir se resta el desplazamiento fÃ­sico de la impresora (GetDeviceCaps PHYSICALOFFSET) para que la posiciÃ³n sea exacta desde el borde del papel.
- `src/CropForm.cs`: recorte con proporciones fijas.
- `src/ImageIO.cs`: carga con GDI+ y, como alternativa, WIC (WebP, HEICâ€¦), orientaciÃ³n EXIF y guardado.
- `src/Snip.cs`: recortes de pantalla. `ValleView.exe /recortes` se queda en segundo plano (icono junto al reloj, se arranca con Windows desde `HKCU\...\Run`, valor Â«ValleView RecortesÂ»). Un gancho de teclado de bajo nivel en su propio hilo captura la tecla elegida (`snip.key`, por defecto Impr Pant) y también Win+Mayús+S y se la quita a Windows, sin tocar su configuraciÃ³n. `SnipOverlay` oscurece la pantalla (en DPI por monitor) para arrastrar una zona o hacer clic en una ventana; `SnipToast` avisa abajo a la derecha y abre el recorte en una `MainForm` del mismo proceso. `KeyRecordForm` aprende la tecla pulsÃ¡ndola (`/aviso` la pregunta la primera vez). El instalador cierra este proceso antes de copiar el exe (evento `ValleView.Recortes.Salir`) y lo vuelve a arrancar.
- `src/Installer.cs`: registro en Windows.
- `src/Theme.cs`: tema oscuro e iconos de la fuente Segoe Fluent Icons.
- `src/Settings.cs`: preferencias guardadas en `%APPDATA%\ValleView\config.txt` (si no existe, lee el de `%APPDATA%\VisorFotos`). Al guardar vuelve a leer el archivo y solo aplica las claves cambiadas por el proceso, porque la ventana normal y la de recortes lo comparten.

## Notas

- El antivirus del equipo de trabajo borrÃ³ scripts `.ps1` creados en el proyecto. Por eso la compilaciÃ³n usa `.cmd`.
