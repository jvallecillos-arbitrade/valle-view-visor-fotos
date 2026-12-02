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

La vista previa se prueba sin el Explorador con `ValleView.exe /vistaprevia <archivo>`; con `VISOR_TEST=<carpeta>` guarda `vistaprevia-<ext>.png` (con PrintWindow, aunque haya ventanas encima) y se cierra. `VISOR_TEST_EXPLORER=<carpeta>` escribe en `explorador.txt` lo seleccionado en la ventana del Explorador más reciente. `VISOR_TEST_DIALOGS=<carpeta>` captura los diálogos pequeños (guardar, tecla de recorte, avisos de recorte) mostrándolos fuera de la pantalla y sin poner el gancho. `VISOR_TEST_SNIP=<carpeta> ValleView.exe <foto>` dibuja la pantalla de recorte fuera de la pantalla sobre esa foto (con lupa, última zona y arrastre), captura la cuenta atrás y prueba la limpieza en una carpeta de prueba (manda dos archivos de prueba a la papelera). `VISOR_TEST_HOOK=<carpeta>` pone el gancho de teclado, lo renueva tres veces y escribe el resultado en `gancho.txt`, sin pulsar teclas. No cierres a la fuerza la app mientras muestra un documento de Office: Word o Excel se quedan abiertos sin ventana.

Todo lo que pasa (arranques, cierres, instalación, gancho de teclado, errores) se apunta en `%APPDATA%\ValleView\registro.txt`; es lo primero que hay que mirar cuando algo falla en el equipo de otra persona.

## Estructura

- `src/MainForm.cs`: ventana principal, barra de herramientas, navegación entre fotos de la carpeta (con precarga), guardar y atajos de teclado. Tres vistas (`ViewMode`): básica (barra agrupada, estilo «Grafito»), estudio (columna de herramientas, panel derecho y miniaturas) e inmersiva (barras flotantes que se ocultan solas; también se usa en pantalla completa). La app siempre abre en la vista guardada en `view.start` (por defecto, básica); se cambia en ⋯ › Configuración.
- `src/ImageCanvas.cs`: lienzo con zoom y desplazamiento, herramientas de anotación, deshacer y rehacer, giro.
- `src/Overlay.cs`: botones y barras dibujados sobre la foto (flechas y barras de la vista inmersiva).
- `src/StudioPanels.cs`: panel derecho y tira de miniaturas de la vista estudio. Las miniaturas salen de Windows (IShellItemImageFactory) en un hilo aparte.
- `src/Annotations.cs`: tipos de anotación. Sus coordenadas están en píxeles de la imagen.
- `src/PrintForm.cs`: diálogo de impresión y `PagePreview`. Trabaja en milímetros. Al imprimir se resta el desplazamiento físico de la impresora (GetDeviceCaps PHYSICALOFFSET) para que la posición sea exacta desde el borde del papel.
- `src/CropForm.cs`: recorte con proporciones fijas.
- `src/ImageIO.cs`: carga con GDI+ y, como alternativa, WIC (WebP, HEIC…), orientación EXIF y guardado.
- `src/Psd.cs`: lector propio de la imagen combinada de los PSD y PSB (RGB, CMYK, grises, duotono e indexado; 8 o 16 bits; sin comprimir o RLE). Windows no trae códec de PSD.
- `src/Log.cs`: registro en `%APPDATA%\ValleView\registro.txt` (lo comparten los dos procesos; cada línea lleva «visor» o «recortes» y el PID; pasa a `registro.anterior.txt` al llegar a 512 KB) y manejadores globales de excepciones. Usa `Log.Error` en los `catch` que puedan esconder un fallo de verdad.
- `src/AboutForm.cs`: ⋯ › «Acerca de ValleView y novedades» (también en el icono junto al reloj): versión de este exe, versión instalada (con botón para actualizar si este exe es más nuevo) y la lista de novedades `Changelog.All`. **Cada versión nueva lleva su entrada arriba de esa lista**, además de subir `AssemblyVersion` en `Program.cs`. Al instalar encima de otra versión, `Installer.Install` apunta `update.from` y `update.to`, y la primera `MainForm` que se abre después enseña esta ventana como «¡Actualizado a la X!» una sola vez (`ShowIfJustUpdated`).
- `src/Updater.cs`: busca la última versión en la API pública de GitHub (`releases/latest` del repositorio, que es público), descarga `ValleView.exe` a `%TEMP%\ValleView actualización`, comprueba que sea ValleView de esa versión (cabecera MZ, ProductName y FileVersion) y lo lanza con `/install /novedades`. El proceso de fondo lo mira una vez cada 20 h (`update.auto`, `update.lastCheck`) y avisa con un globo; al pulsarlo se abre Acerca de con el botón «Instalar». Solo se manda un User-Agent «ValleView/<versión>», nada del equipo. Para que funcione, **cada versión publicada debe llevar `ValleView.exe` como archivo adjunto** y la etiqueta `vX.Y.Z` igual a `AssemblyVersion`. Si el exe instalado está abierto, `Installer.CopyExe` lo renombra a `ValleView.exe.anterior-<fecha>` (Windows lo permite) y copia el nuevo; `CleanAside` borra los apartados al arrancar. `VISOR_TEST_UPDATE=<carpeta>` lee `release.json` de esa carpeta, consulta GitHub, descarga sin instalar y captura la ventana con una versión disponible.
- `src/Choice.cs`: pregunta con botones que dicen lo que hacen («Guardar copia», «Sobrescribir»…), en lugar de Sí / No / Cancelar.
- `src/Snip.cs`: recortes de pantalla. `ValleView.exe /recortes` se queda en segundo plano (icono junto al reloj, se arranca con Windows desde `HKCU\...\Run`, valor «ValleView Recortes»). Un gancho de teclado de bajo nivel en su propio hilo captura la tecla elegida (`snip.key`, por defecto Impr Pant) y también Win+Mayús+S y se la quita a Windows, sin tocar su configuración. `SnipOverlay` oscurece la pantalla (en DPI por monitor) para arrastrar una zona o hacer clic en una ventana; `SnipToast` avisa abajo a la derecha y abre el recorte en una `MainForm` del mismo proceso. `KeyRecordForm` aprende la tecla pulsándola (`/aviso` la pregunta la primera vez). El instalador cierra este proceso antes de copiar el exe (evento `ValleView.Recortes.Salir`) y lo vuelve a arrancar. El proceso funciona si están activos los recortes (`snip.enabled`) o la vista previa (`preview.enabled`); `SnipHost.SetOption` lo arranca, lo reinicia o lo para. Windows retira sin avisar un gancho de bajo nivel que tarde en responder, así que se renueva cada 5 minutos, al desbloquear la sesión y al volver de suspensión. Si al abrir la ventana normal ese proceso debería estar en marcha y no lo está, se arranca. Win+Mayús+S no se puede elegir como tecla propia (ya se recoge siempre); si estaba guardada, se usa Impr Pant. Si el recorte no se puede copiar o guardar, el aviso lo dice y ofrece reintentar. La tecla con Ctrl (por defecto Ctrl+Impr Pant), con Mayús o Ctrl+Win+Mayús+S recortan tras una cuenta atrás de 3 s (`DelayedKeys`; muchas teclas de recorte mandan Win+Mayús+S, así que Mayús no se distingue y por eso se enseña Ctrl) (`SnipCountdown`, que no se activa para no cerrar los menús abiertos); el icono también ofrece 5 s y «Repetir la última zona» (`snip.last`, en coordenadas de pantalla). En la pantalla de recorte, R repite la última zona, L enciende o apaga la lupa (`snip.magnifier`) y las flechas mueven el cursor un píxel. Opciones en `config.txt`: `snip.save` (guardar en la carpeta o solo copiar), `snip.folder` (vacío = Imágenes\Recortes) y `snip.keepDays` (los «Recorte *.png» más antiguos van a la papelera al arrancar y cada 6 horas; nunca se toca otro archivo). El proceso de fondo relee la configuración antes de cada recorte, así que la ventana normal no necesita reiniciarlo para estas opciones.
- `src/QuickPreview.cs`: vista previa con Espacio, como la de Mac. El gancho de `Snip.cs` retiene el Espacio si el foco está en la lista de archivos del Explorador o del escritorio (`DirectUIHWND`/`SysListView32` dentro de `SHELLDLL_DefView`) y no se ha tecleado nada en 800 ms. `ExplorerView` lee la selección por COM (ShellWindows › IShellBrowser de la pestaña activa › IFolderView, en formato «Shell IDList Array»); si no hay nada, reenvía el Espacio. La ventana muestra fotos con `ImageIO`, vídeo y audio con Media Foundation (MFPlay), texto y ZIP propios, y lo demás con los visores del panel de vista previa de Windows (IPreviewHandler, en otro proceso). Si no hay visor, la miniatura de Windows (grande si el programa del formato da una miniatura de verdad). Los `.ai` con PDF dentro se abren con el visor de PDF, que se ajusta a la mesa de trabajo. La ventana se cierra al pasar a otra ventana (`preview.closeOnBlur`, activo por defecto), salvo que el foco vaya a una ventana hija, como el visor de Word. Si QuickLook está abierto, se avisa: los dos usan el Espacio. Los documentos descargados de internet no se ven: Windows y Office lo bloquean.
- `src/Installer.cs`: registro en Windows.
- `src/Theme.cs`: tema oscuro e iconos de la fuente Segoe Fluent Icons.
- `src/Settings.cs`: preferencias guardadas en `%APPDATA%\ValleView\config.txt` (si no existe, lee el de `%APPDATA%\VisorFotos`). Al guardar vuelve a leer el archivo y solo aplica las claves cambiadas por el proceso, porque la ventana normal y la de recortes lo comparten.

## Notas

- El antivirus del equipo de trabajo borró scripts `.ps1` creados en el proyecto. Por eso la compilación usa `.cmd`.
