# ValleView

Visor de fotos para Windows: ver, editar, anotar e imprimir con recorte, tamaño exacto en cm y posición en el papel.

## Instalar en un PC nuevo

La forma rápida: descarga `ValleView.exe` de la última versión en **Releases**, ábrelo y responde **Sí** cuando pregunte si quieres instalarlo.

Para compilarlo tú:

1. Descarga el repositorio (botón **Code → Download ZIP**) y descomprímelo.
2. Haz doble clic en `build.cmd`. Compila la app con lo que ya trae Windows.
3. Abre `bin\ValleView.exe` y responde **Sí** cuando pregunte si quieres instalarla.

Para que las fotos se abran siempre con ella: clic derecho en una foto → **Abrir con** → **Elegir otra aplicación** → **ValleView** → **Siempre**.

## Funciones

- Navegar por las fotos de la carpeta, zoom, giro, pantalla completa y arrastrar y soltar. Abre JPG, PNG, GIF, TIFF, WebP, HEIC, AVIF, PSD de Photoshop y SVG, entre otros.
- Edición: recortar y enderezar (**C**; libre o 1:1, 4:3, 3:2, 16:9…), voltear, cambiar el tamaño y mejora automática, en todas las vistas. En la vista estudio, la pestaña **Editar** añade luz y color (exposición, contraste, luces, sombras, saturación, temperatura, nitidez), filtros, curvas y niveles con histograma, y tapar zonas pixelando o desenfocando (**D**). Los ajustes se ven antes de aplicarlos y todo se puede deshacer.
- Anotaciones: lápiz, resaltador, línea, flecha, rectángulo, elipse, texto y borrador, con deshacer.
- Recortes de pantalla: con **Impr Pant** (u otra tecla que elijas) se oscurece la pantalla, arrastras una zona o haces clic en una ventana, y el recorte se copia al portapapeles y se guarda en `Imágenes\Recortes`. El aviso de abajo a la derecha lo abre en ValleView para anotarlo. **Ctrl+Impr Pant** recorta dentro de 3 segundos (para abrir antes un menú desplegable); también vale Ctrl con la tecla de recorte del teclado, si la tiene. Al elegir la zona hay una lupa para afinar el borde (L la oculta, las flechas mueven el cursor un píxel) y **R** repite la última zona. Se puede elegir la carpeta, dejar de guardar los recortes (solo se copian) o mandar a la papelera los de más de 7, 30 o 90 días. Todo se configura en ⋯ › Configuración › Recortes de pantalla o en el icono junto al reloj.
- Vista previa rápida: marca un archivo en el Explorador o en el escritorio y pulsa **Espacio**. Se ven fotos, PSD de Photoshop, archivos de Illustrator, vídeos, audio, PDF, Word, Excel, PowerPoint, texto y el contenido de los ZIP. **← →** cambian de archivo, **Intro** lo abre, y **Espacio**, **Esc** o hacer clic en otra ventana la cierran. Los Word, Excel y PowerPoint recibidos por correo, que Windows bloquea, se ven en una vista simplificada (sin Office ni macros); el botón «Desbloquear y ver como en Office» quita el bloqueo si te fías del archivo. Se configura en ⋯ › Configuración › Vista previa con Espacio.
- ⋯ › Acerca de ValleView y novedades: qué versión tienes instalada y qué trae cada versión. ⋯ › Buscar actualizaciones descarga e instala la última; además avisa sola una vez al día (se desactiva en ⋯ › Configuración).
- Si algo falla, el detalle queda en `%APPDATA%\ValleView\registro.txt` (⋯ › Configuración › Abrir el registro de errores).
- Impresión: elegir impresora, papel y orientación; recortar con proporciones fijas; tamaños predefinidos (10×15, 13×18, carné…) o en cm; posición numérica, con botones de alineación o arrastrando; zona no imprimible marcada; aviso de resolución; marcas de corte. Varias fotos por hoja: las que quepan de un tamaño (carné, 9×13…), un número fijo (2, 4, 6, 9…) o columnas y filas a mano, repartidas por igual con la separación que elijas.

Detalles técnicos en [CLAUDE.md](CLAUDE.md).
