# Manual de usuario de GamePowerCenter (GPC)

## Introducción

GamePowerCenter (GPC), basado en los conceptos de diseño de QuickPlay, es una plataforma para coleccionar y administrar juegos. Permite organizar juegos de Windows y de distintos emuladores, con información textual e imágenes para cada título. Está diseñado para admitir la mayoría de los juegos de Windows y emulados. GPC no incluye juegos, emuladores ni otro software protegido por derechos de autor; el usuario debe obtener esos archivos por su cuenta.

---

# 1. Interfaz de usuario

La ventana principal contiene la barra de comandos superior, el área central de contenido y la barra de estado inferior.

## 1.1 Barra de comandos superior

- **Ejecutar juego:** seleccione un juego y haga clic con el botón izquierdo para iniciarlo con el emulador predeterminado. Con el botón derecho puede elegir otro emulador disponible.
- **Buscar ROM:** analiza los archivos del juego después de configurar la plataforma.
- **Búsqueda por palabras clave:** introduzca términos y elija uno de los cinco ámbitos de búsqueda.
- **Modo de edición:** actívelo antes de modificar datos. **Bloquear datos** guarda los cambios y **Descartar** cancela la edición.
- **Vaciar:** elimina todos los datos de la plataforma seleccionada. No se puede deshacer tras confirmar; haga una copia de seguridad.
- **Configuración y administración del sistema:** acceso a los ajustes y funciones de administración de GPC.
- **Cambiar modo:** el modo predeterminado es **Modo de datos**; también está disponible **Modo de tarjetas**.
- **Ayuda:** descripciones de funciones, información de configuración y estadísticas de la colección.

## 1.2 Área central de contenido

A la izquierda está el árbol de plataformas, en el centro la tabla de información del juego y a la derecha las imágenes organizadas en pestañas. **Modo de tarjetas** muestra tarjetas con texto breve y miniaturas, combinando las áreas central y derecha. En Full HD (FHD) se pueden mostrar hasta 18 tarjetas por página en una cuadrícula de 6 × 3.

### Estructura predeterminada del árbol

- **Favoritos:** agregue juegos preferidos o frecuentes para encontrarlos y ejecutarlos rápidamente.
- **Todos los juegos:** reúne juegos de Arcade, consolas domésticas, portátiles y PC para navegar y buscar entre plataformas.
- **Arcade:** principalmente para MAME y MAME Softlist. Se recomienda colocar emuladores arcade antiguos como Zinc, FinalBurn y Raine en **Consola doméstica**.
- **Consola doméstica:** organiza juegos de sistemas como NES y Super Nintendo.
- **Consola portátil:** organiza juegos como Game Boy.
- **PC:** organiza juegos DOS emulados y juegos de Windows. Se admiten accesos directos, por lo que también se pueden agregar juegos de Steam y Epic.
- **Series:** cree series propias, como Final Fantasy, Dragon Quest o Castlevania. Cada juego solo puede pertenecer a una serie.

## 1.3 Barra de estado inferior

Al seleccionar una plataforma se muestran datos básicos, como el número de juegos. Durante las operaciones también aparecen mensajes de estado.

---

# 2. Primeros pasos

## 2.1 Añadir una plataforma

Haga clic derecho en **Arcade**, **Consola doméstica**, **Consola portátil** o **PC**, y seleccione **Añadir plataforma**. Introduzca el nombre, la carpeta de búsqueda predeterminada y la extensión predeterminada (por ejemplo, `.zip`).

Coloque los iconos personalizados en `icons\platforms` dentro de la carpeta de GPC. Pulse **Actualizar** para seleccionarlos en la lista. **Nombre de plataforma para búsqueda de imágenes en línea** se utiliza para buscar imágenes de plataformas mediante LaunchBox. Pulse **Guardar**.

## 2.2 Añadir un emulador

Haga clic derecho en la plataforma, seleccione **Configurar emuladores** y pulse **Añadir emulador**. Introduzca el nombre, la ruta del ejecutable y los parámetros de inicio predeterminados. Puede cambiar el orden de varios emuladores.

## 2.3 Configurar carpetas de imágenes y manuales (recomendado, opcional)

Seleccione **Configurar ubicaciones de imágenes y manuales** en el menú contextual de la plataforma. Defina las carpetas de cada tipo de imagen y la carpeta de manuales. También puede establecer una imagen representativa y una descripción de la plataforma. Se mostrarán a la derecha cuando no haya ningún juego seleccionado.

## 2.4 Buscar ROM

Tras configurar la plataforma y el emulador, pulse **Buscar ROM** y elija el modo automático o manual. Los juegos que no estén en la lista se añadirán al finalizar.

## 2.5 Editar datos del juego

Pulse **Editar datos** para entrar en el modo de edición. Se recomienda añadir primero los elementos necesarios en **Administración de tipos de juego** y **Administración de idiomas de juego**, dentro de **Configuración y administración del sistema**. Al terminar, pulse **Bloquear datos**.

## 2.6 Añadir imágenes

1. **Manualmente:** cambie el nombre de la imagen para que coincida con el archivo del juego y colóquela en la carpeta configurada.
2. **Arrastrar y soltar:** arrastre la imagen al área derecha.
3. **Búsqueda en línea:** utilice la búsqueda de imágenes en línea de GPC.

Solo se muestra una imagen por juego y por categoría de imagen.

## 2.7 Añadir manuales

Arrastre el manual PDF del juego al área de imágenes de la derecha. GPC generará automáticamente una imagen de la portada.

---

# 3. Notas importantes

- **Diferencias de configuración de MAME, Raine, FBNeo y Softlist:** La creación y configuración de estos módulos es distinta de la de otras plataformas. Los tipos de imagen predeterminados también pueden variar. Siga el procedimiento correspondiente a cada módulo.
- **Creación de bases de datos de MAME, Raine y FBNeo:** Antes de escanear ROM, ejecute **Analizar datos básicos** para crear la base de datos. Configure el ejecutable principal y utilice el XML generado por ese ejecutable para crearla. Durante el análisis de MAME, dos fuentes de datos pueden dejarse vacías si no se encuentran; en ese caso no estarán disponibles los datos de género e idioma de los juegos. Por último, puede añadir un archivo LST con títulos alternativos para obtener nombres traducidos.
- **Información externa de MAME, Raine y FBNeo:** Puede configurar `mameinfo.dat` (exclusivo de MAME), `history.xml` y `command.dat`. Si alguno contiene información del juego seleccionado, se mostrará en el panel de imágenes de la derecha.
- **Configuración de Softlist:** El primer nivel de Softlist solo crea categorías de juegos. Entre en una categoría y cree una plataforma para poder escanear juegos. Antes de configurar la plataforma, coloque los XML correspondientes en la carpeta `hash` del directorio de MAME. Softlist también permite analizar automáticamente, crear la estructura de plataformas y escanear todas las ROM. Abra **Analizar y escanear Softlist** y siga los pasos **Analizar → Crear estructura de plataformas → Escanear ROM automáticamente**.
- **Imágenes de disco y herramientas externas:** Si un juego necesita una imagen de disco, configure su carga en los ajustes del emulador. GPC también permite desmontar la imagen al cerrar el juego y elegir si se utiliza software para asignar el joystick al teclado.
- **Edición por lotes de datos de juegos:** Seleccione varios juegos y haga clic con el botón derecho para modificar en lote el género, idioma, empresa, 18+, emulador de ejecución, tipo de medio, estado de completado y serie clásica.
- **Importar datos de QuickPlay:** Importe los archivos INI exportados por QuickPlay para reutilizar los datos de texto existentes sin tener que introducirlos de nuevo.
- **Cambiar el nombre de una plataforma:** Exporte primero la plataforma a un ZIP. En el árbol de plataformas predeterminado, haga clic con el botón derecho y seleccione ese ZIP; introduzca el nuevo nombre para crear otra plataforma con el mismo contenido. Compruebe que la nueva plataforma funciona correctamente antes de eliminar la original.
- **Administración de campos de datos del juego:** En **Configuración y administración del sistema → Administración de elementos del modo Datos**, configure qué campos se muestran, se ocultan y su orden.
- **Datos básicos de la plataforma:** GPC da importancia a los datos personalizados por el usuario. Ejecute periódicamente **Crear datos básicos de la plataforma** o acepte generarlos al realizar una copia de seguridad. Así, los datos personalizados podrán restaurarse automáticamente al crear la estructura de plataformas de Softlist o al escanear ROM.
- **Copia de seguridad y restauración:** GPC ofrece funciones de copia de seguridad y restauración. Realice copias periódicas para evitar perder la colección por errores de datos o imprevistos.

---

# 4. Funciones especiales

## 4.1 Varios idiomas

GPC admite chino tradicional y simplificado, inglés, japonés, coreano, francés, alemán, español, portugués e italiano. Cambie el idioma en **Configuración y administración del sistema → Idioma de la interfaz** y reinicie GPC.

## 4.2 Grupos

En el modo de datos, seleccione dos o más juegos para agruparlos. Es útil cuando un juego tiene varios archivos o versiones en distintos idiomas. MAME y Softlist también pueden crear grupos automáticamente después del análisis. De forma predeterminada solo se muestra el contenedor; **Expandir grupo** muestra los juegos.

## 4.3 Copia rápida de texto

Sin entrar en el modo de edición, mantenga pulsada `Alt` y haga clic con el botón derecho en el texto de la lista. Si se trata de una ruta, GPC copia solo el nombre del archivo, no la ruta completa.

## 4.4 Intercambiar título y traducción

Se recomienda usar el inglés como título para facilitar la búsqueda de información e imágenes. Los nombres en otros idiomas pueden introducirse en el campo **Traducción**.

1. **Intercambio automático según el idioma del juego:** intercambia la visualización cuando el idioma del juego difiere del idioma objetivo de **Administración de nombres de juegos y configuración de IA**.
2. **Intercambio forzado:** intercambia título y traducción independientemente del idioma.

## 4.5 Traducción de títulos mediante IA

GPC puede traducir títulos automáticamente. Si el idioma del juego difiere del idioma objetivo, haga clic derecho y elija **Buscar traducción**. Configure un modelo y una clave API de Gemini, Groq u OpenRouter; basta con un servicio. El idioma de destino depende del idioma del juego indicado en la lista. Las claves API se cifran mediante Windows DPAPI y no se guardan en texto sin formato.

## 4.6 Captura de pantalla del juego

Durante el juego, pulse `Ctrl + Alt + C`. GPC abre la imagen con el visor configurado en **Configuración de programas de imágenes y manuales**. También puede guardarla directamente en la carpeta Title o Screenshot del juego; esta opción no admite archivos ZIP de imágenes.

## 4.7 Traducción de capturas

Pulse `Ctrl + Alt + T` para capturar la pantalla y traducir el texto. El idioma del juego debe ser distinto del idioma objetivo y debe configurarse un modelo Gemini con su clave API. En la parte inferior de la configuración de plataforma se puede definir el tamaño de referencia del texto traducido.

## 4.8 Tiempo de juego

GPC registra automáticamente el tiempo cuando inicia un juego. El tiempo de un grupo es la suma del tiempo de todos los juegos que contiene.

## 4.9 Seguimiento de juegos con varios procesos de inicio

Algunos emuladores y juegos de Windows inician primero un lanzador distinto del proceso o ventana que ejecuta realmente el juego. Esto puede afectar al seguimiento, las capturas y las estadísticas de tiempo. En el Administrador de tareas de Windows, identifique la ventana real y anote una parte distintiva de su nombre.

**Juegos emulados:** en la configuración del emulador active **El ejecutable del emulador es un lanzador** e introduzca el nombre en **Nombre real de la ventana del emulador**.

**Juegos de Windows:** añada `WndName="{nombre de ventana}"` en las notas del juego.

## 4.10 Forzar la visualización de la interfaz

Si la configuración de seguimiento es incorrecta o se produce un fallo, GPC puede no volver a mostrarse al cerrar el juego. Haga clic derecho en el icono de GPC del área de notificación de Windows y seleccione **Forzar visualización de UI**. Si se utiliza mientras el juego sigue ejecutándose, GPC dejará de capturar, traducir capturas y registrar el tiempo de ese juego.

## 4.11 Crear datos básicos de plataforma

MAME y Softlist ya incluyen datos básicos; otras plataformas no. Después de editar los juegos, use **Crear datos básicos de plataforma** para guardar los datos actuales. Si más adelante vacía la plataforma, un nuevo análisis podrá restaurar los datos, incluidos los grupos.

## 4.12 Diagnóstico de integridad de datos

Al añadir, modificar o eliminar datos pueden acumularse errores. Esta función comprueba la integridad e intenta reparar algunos errores identificables.

## 4.13 Buscar juegos similares entre plataformas

Haga clic derecho en un juego y seleccione **Buscar juegos similares entre plataformas**. GPC cambia a **Todos los juegos** y busca con las palabras clave del juego original.

## 4.14 Volver a la plataforma original

En **Todos los juegos**, haga clic derecho en un juego y seleccione **Volver a la plataforma XX** para regresar a su plataforma original.

## 4.15 Estadísticas

Las estadísticas incluyen **Totales**, **Estadísticas de imágenes y manuales** y **Top 10 del tiempo de juego**.

## 4.16 Indicador de imágenes completas

Cuando se hayan recopilado todos los tipos de imagen necesarios, GPC puede mostrar un círculo verde después del nombre del archivo. Active la opción en **Configuración de programas de imágenes y manuales**. También puede excluir del cálculo tipos que no desee recopilar, como imágenes 3D de cajas o imágenes promocionales.

## 4.17 Tipo de medio del juego

El campo **Tipo de medio del juego** ofrece cuatro opciones adicionales además de la predeterminada. Elija la que corresponda a su colección. Afecta a los tipos de imagen mostrados a la derecha en el modo de datos, al indicador de integridad y a las estadísticas relacionadas.

---

## 4.18 Arrastrar y soltar

Al arrastrar una imagen de juego al área de imágenes, GPC cambia automáticamente su nombre según el tipo de imagen del área de destino y la copia en la carpeta correcta. Al arrastrar un manual PDF, GPC cambia el nombre del archivo y lo copia en la carpeta correcta; también copia la primera página para mostrarla como imagen de portada. Si no hay ningún juego seleccionado, al arrastrar una imagen al área se tratará como una imagen de plataforma o de serie y se colocará en la ventana de configuración para que el usuario la confirme.

## 4.19 Crear descripciones de plataforma con IA

Cuando no haya ningún juego seleccionado, haga clic con el botón derecho en el área de imágenes y elija **Buscar descripción de plataforma (serie)** para crear mediante IA una descripción de la plataforma o de la serie.

# 5. Comentarios y soporte

Si encuentra problemas o desea proponer funciones o mejoras, abra **Ayuda → Comentarios y soporte** y seleccione la opción correspondiente. GPC está mantenido y desarrollado principalmente por una sola persona, por lo que las respuestas y mejoras pueden tardar. Se invita a los usuarios con experiencia a participar en los debates y ayudar a otros miembros de la comunidad.

¡Gracias por apoyar y compartir sus comentarios sobre GamePowerCenter!
