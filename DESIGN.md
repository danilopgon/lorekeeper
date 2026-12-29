# DESIGN.md — Lorekeeper UI System: Codex Lithographica (Future Medieval)

> **Source of Truth** para el sistema de diseño de Lorekeeper.
> Un códice leído por una máquina: la solemnidad de los frontispicios litográficos (*The Green Knight*) y la precisión de un terminal (*Newsreader* + *IBM Plex Mono*). Dentro del Future Medieval se sitúa en la rama sobria y tecnológica (referencias: teenage engineering EP–1320 medieval, Dither Boy / Script Slayer), no en la maximalista de blackletter y ornamento denso.

---

## 1. Principios de Diseño

1. **Light-First / Codex Pergamino:** un único fondo de pergamino (`#fcf9f3`) sobre el que se compone todo; la estructura la dan filetes de tinta, no tarjetas. Huye deliberadamente del "gris dashboard corporativo" y de las cajas blancas con sombra.
2. **Trilogía Tipográfica Canónica** (§3):
   - **Display / Monumental:** *Cinzel Decorative* solo para títulos de página (`h1`).
   - **Editorial / Prosa:** *Newsreader* para lectura, subtítulos, etiquetas de formulario y enlaces.
   - **Datos / Máquina:** *IBM Plex Mono* para datos reales (fechas, recuentos, identificadores, localizadores `L. 84`) y para la acción principal. Es la capa "cifras digitales" del EP–1320.
3. **Color Semántico Litográfico:** pimentón para acción, acento y estado afirmativo, nunca verde de SaaS. Hierro azul y oro para distinciones secundarias. La paleta, sola, se lee como el look "crema + serif + terracota" que se asocia a lo generado; la identidad la dan la tipografía, la estructura de códice y la imagen del craft pass (#17).
4. **Marginalia y Foliación con dato:** la foliación y la información contextual aportan un hecho (cuántas campañas, qué campaña, qué localizador). Una línea de folio sin dato es decoración y no se usa.
5. **Sobriedad:** ornamento, textura e ilustración son herramientas opcionales del craft pass (#17), no un requisito de cada pantalla.

---

## 2. Design Tokens

Implementados en `apps/web/src/styles.css` como variables de tema de Tailwind v4 (`@theme` para primitivos, `@theme inline` para semánticos que referencian otros tokens). Cada token `--color-*` genera utilidades (`bg-*`, `text-*`, `border-*`).

| Grupo | Token | Valor | Uso |
| --- | --- | --- | --- |
| Pergamino | `parchment-base` / `-subtle` / `-dim` / `-dark` | `#fcf9f3` / `#f6f3ed` / `#ede9e1` / `#dcdad4` | Fondo, zonas hundidas, estados deshabilitados |
| Tinta | `ink-primary` / `-secondary` / `-tertiary` / `-border` | `#191c1b` / `#424745` / `#717876` / `#d4d0c7` | Texto, texto secundario, bordes de campo |
| Pimentón | `pimenton` / `-deep` / `-light` / `-border` | `#dd4124` / `#b33018` / `#fbeee9` / `rgba(221,65,36,.35)` | Acento grande y foco / acción y texto de acento / tinte / borde |
| Secundarios | `gold-halo`, `iron-blue`, `amber-hidden` | `#c8963e`, `#23395d`, `#b45309` | Ornato, distinciones, asimetría de conocimiento |
| Superficie | `surface`, `surface-dim`, `surface-sunken`, `surface-accent-tint` | pergamino base / subtle / dim / pimentón light | Fondo único; una zona hundida por región que lo necesite |
| Superficie | `surface-raised` | `#ffffff` | Reservado (p. ej. un futuro panel de cita). No es el contenedor por defecto |
| Sobre acento | `on-accent` | pergamino base | Texto sobre pimentón profundo (no blanco puro) |
| Filetes | `border-muted`, `border-strong`, `border-accent` | tinta 14 %, tinta 35 %, pimentón borde | Separadores punteados, filetes de sección |
| Estado | `state-canonical`, `state-hidden`, `state-boundary` | pimentón, ámbar, tinta terciaria | Bloques de evidencia (§4.B) |
| Tracking | `tracking-action`, `-ceremonial`, `-monumental`, `-tightest` | `0.1em`, `0.22em`, `0.35em`, `-0.03em` | Botón principal, folio, rótulos, ajuste óptico |
| Movimiento | `--duration-fast` / `-normal` / `-slow` | 120 / 240 / 400 ms | Solo color y opacidad; anulado con `prefers-reduced-motion` |
| Craft (#17) | `--paper-grain-opacity`, `--dither-illustration-color` | `0.035`, pimentón | Declarados, aún sin aplicar |

No hay sombras de contenedor: la profundidad se expresa con filetes y la zona hundida.

### Combinaciones de contraste verificadas (WCAG 2.2)

| Texto / elemento | Fondo | Ratio | Uso permitido |
| --- | --- | ---: | --- |
| `ink-primary` | pergamino base | 16.34 | Todo |
| `ink-secondary` | pergamino base / dim | 9.01 / 7.82 | Texto secundario a cualquier tamaño |
| `ink-tertiary` | pergamino base | 4.30 | Solo texto grande (≥ 24 px, o 18.66 px en negrita) y bordes de campo (≥ 3:1) |
| `pimenton-deep` | pergamino base / dim | 5.96 / 5.17 | Texto de acento, errores, enlaces, datos mono |
| `pimenton` | pergamino base | 4.12 | Solo texto grande, foco (3 px) y elementos no textuales |
| `on-accent` | `pimenton-deep` | 5.96 | Botón principal |
| `on-accent` | `ink-primary` / `ink-secondary` | 16.34 / 9.01 | Botón principal en hover / active |
| `ink-secondary` | `parchment-dim` | 7.82 | Botón deshabilitado |

---

## 3. Tipografía e integración con Tailwind v4

Fuentes servidas con la aplicación (sin CDN) desde paquetes `@fontsource` versionados en `apps/web/package.json` (licencia SIL OFL 1.1 incluida en cada paquete). Solo el subconjunto `latin`, que cubre el español, y `font-display: swap`.

| Rol | Familia | Pesos / estilos cargados | Token / utilidad | Fallback |
| --- | --- | --- | --- | --- |
| Display (`h1`) | Cinzel Decorative | 700 | `--font-display` / `font-display` | Georgia, Times New Roman, serif |
| Lectura y UI | Newsreader | 400, 400 italic, 600 | `--font-serif` / `font-serif` (fuente por defecto) | Georgia, Times New Roman, serif |
| Datos y acción | IBM Plex Mono | 400, 600 | `--font-mono` / `font-mono` | ui-monospace, Menlo, Consolas, monospace |

Reglas:

- Una familia por rol. Bodoni Moda queda como alternativa de diseño no cargada; no se añade blackletter.
- Cinzel Decorative es casi toda versal: no se aplica `uppercase` ni tracking ceremonial a los títulos, y se adaptan con `text-balance` y `wrap-break-word`.
- Mono solo para datos reales y la acción principal; nunca para etiquetas de formulario ni para enlaces.
- Para añadir un peso, se importa su `latin-<peso>.css` en `styles.css` y se documenta aquí.

---

## 4. Componentes y patrones

### Implementados

| Pieza | Dónde | Contrato |
| --- | --- | --- |
| `action-primary` | `@utility` en `styles.css` | Acción principal de una región (`button`, o `a` solo si la acción navega a un flujo). Mono 600, versales, `tracking-action`, pimentón profundo con `on-accent`; hover tinta, active tinta secundaria; deshabilitado por tres canales (fondo, tinta, cursor) más el atributo `disabled`, o `aria-disabled="true"` cuando el botón puede tener el foco (envíos en curso), para no perderlo. Una sola por región. |
| `action-link` | `@utility` | Navegación y acciones secundarias. Newsreader 600, pimentón profundo subrayado; hover tinta; `aria-current="page"` en tinta con subrayado grueso. Área táctil ampliada con `py-2` en las navegaciones. |
| `field-input` | `@utility` | Borde `ink-tertiary` (≥ 3:1), fondo pergamino; `aria-invalid="true"` pasa el borde a pimentón profundo; el error es texto asociado con `aria-describedby`, nunca solo color. Etiqueta visible en Newsreader. |
| `folio` | `@utility` | Línea de foliación: mono, versales, tracking ceremonial, pimentón profundo. Solo con un dato real ("3 campañas"); se omite si no lo hay. Sin separadores `·` ni `◆` de relleno. |
| `codex-row` + `codex-margin` | `@utility` | Retícula de página de códice: columna de marginalia (≈1/4, alineada a la derecha en escritorio) para datos y rúbricas (`h2` de sección, fechas, recuento, navegación de sección) junto a la columna de lectura (≈3/4). En móvil la marginalia pasa al flujo, encima de su contenido. |
| Lenguaje de filetes | `rule-double`, `codex-rule`, punteado | Un solo lenguaje con tres pesos: doble (4 px) bajo el título de página, filete sencillo `border-strong` entre regiones, punteado entre filas. Nunca dos separadores seguidos; nunca tarjeta dentro de tarjeta. |
| `drop-cap` | `@utility` | Capitular en Cinzel pimentón profundo para la entradilla, solo en escritorio (≥ 48 rem); en móvil ocupa demasiado. Una por página como máximo y solo si hay entradilla. |
| Barra superior | `app.component.html` | Wordmark "Lorekeeper" en Cinzel, enlace a Campañas, filete inferior. Única pieza de chrome global. |
| Zona hundida | `bg-surface-sunken` | Una por región cuando agrupa controles (el formulario de creación). |
| `app-page-header` | `shared/ui/page-header` | Cabecera de página en `codex-row`: en el margen, folio opcional con dato o contenido `[pageHeaderMargin]` (p. ej. fecha de creación); en la columna de lectura, único `h1` en Cinzel con `rule-double` y contenido proyectado (entradilla). |
| Workspace | `campaign-workspace-shell` | El `h1` es la campaña con "Creada" + fecha mono en el margen; la navegación Chat / Fuentes / Estado (`aria-current`) y "Todas las campañas" forman la rúbrica de margen de la sección. Los estados (cargando, enlace no válido, no encontrada, error recuperable) sustituyen el `h1` por el estado y conservan el enlace a Campañas. |
| Fila de fuente (`SourceStatusRow`) | `features/sources/ui/source-row` | Título (`h3`), estado en texto mono (Disponible en tinta, Error en pimentón profundo, En cola y Procesando en tinta secundaria), origen · categoría · estado de conocimiento · fecha de la última publicación. Una actualización pendiente o fallida va en su propia línea, aparte de la disponibilidad. Las acciones son `action-link`; editar, actualizar y quitar se abren en una zona hundida dentro de la fila y devuelven el foco a la acción que las abrió, o al título de la fila si esa acción ya no existe. Los cambios de estado se anuncian en una región `aria-live` educada. |
| Importación (`IngestionDropzone`) | `features/sources/ui/file-import` | Zona de borde punteado con un `input type="file"` etiquetado y arrastrar y soltar como atajo. La revisión lista cada archivo en mono con formato, título editable, categoría, estado de conocimiento y destino; los archivos no válidos y los duplicados dicen por qué en texto. Una `action-primary` con el recuento («Importar 2 archivos») y un resumen final por archivo. |
| Búsqueda (`SourceSearch`) | `features/sources/ui/source-search` | Formulario `role="search"` con etiqueta visible encima de la lista de Fuentes. Mientras tiene texto, sus resultados sustituyen todo lo que hay debajo (importar, pegar y lista); «Borrar búsqueda» lo devuelve. Cada resultado: título de la fuente como enlace (`h3`), localizador en `folio` («Sesión 2 › El río, líneas 5–7», sin `·`) y el fragmento en `font-serif italic text-ink-secondary`, recortado a cuatro líneas. Buscando, sin resultados y error son texto; el recuento se anuncia en una región `aria-live` educada. |
| Fragmento (`SourceInspect`) | `features/sources/pages/source-inspect` | Texto publicado en una zona hundida con el número de línea en mono `ink-tertiary` (oculto a lectores de pantalla). Las líneas citadas forman una `section` con nombre («Fragmento encontrado: Líneas 5–7»), filete izquierdo pimentón y fondo `surface-accent-tint`, y reciben el foco. Si la fuente cambió y esas líneas ya no son un fragmento, no se marca nada y se dice. |
| Conversaciones (`ChatThreadList`) | `features/chat/ui/thread-list` | En `/chat`, `h2` «Conversaciones» con el recuento en `folio`. Encima de la lista, el estado de las fuentes en texto: sin fuentes («Añade fuentes para consultar esta campaña.» con enlace a Fuentes), ninguna disponible todavía, o algunas sin disponer. Debajo, en una zona hundida, el campo «Nueva conversación» (`ChatComposer`). Cada conversación es una fila punteada con su título como enlace (`h3`, «Nueva conversación» si aún no tiene) y «Última actividad» con la fecha. Cargando y error con Reintentar son texto. |
| Pregunta (`ChatComposer`) | `features/chat/ui/composer` | `textarea` `field-input` con etiqueta visible y `action-primary` «Preguntar». Intro envía y Mayús+Intro añade una línea, como dice la pista bajo el campo. Una pregunta vacía o rechazada muestra el motivo en pimentón profundo en lugar de la pista y conserva el texto. Mientras un turno responde, el borrador se puede escribir pero «Preguntar» queda `aria-disabled`. |
| Conversación (`ChatThread`) | `features/chat/pages/thread` | En `/chat/{threadId}`, «Todas las conversaciones» como enlace de vuelta, el título como `h2` y Renombrar y Borrar como `action-link`, que abren su formulario o confirmación en una zona hundida y devuelven el foco a la acción que los abrió. Debajo, los turnos en orden y, en una zona hundida, el campo «Nueva pregunta» (`ChatComposer`). La respuesta en curso aparece a medida que llega; una región `status` oculta anuncia solo «Respondiendo…», «Respuesta lista.» o el motivo del fallo, nunca el texto. No encontrada y error recuperable sustituyen el `h2`. |
| Turno (`ChatTurn`) | `features/chat/ui/chat-turn` | `article` nombrado por la pregunta (`h3`). La respuesta se pinta solo como texto (es salida del modelo): cada marcador `[n]` de una cita existente es un botón mono que lleva el foco a su fragmento, y cualquier otro marcador queda como texto. Debajo, los fragmentos citados con filete izquierdo `border-strong`: número y título de la fuente en mono (§4.D), localizador, estado de conocimiento y sesión, y el fragmento en cursiva recortado a cuatro líneas. Si la cita es de un dato aceptado, antes va «Dato aceptado» en `folio`, el dato («Mirela Vos · ubicación: Puerto Gris», clave en mono pimentón profundo y valor en 600, con «editado» si el director lo cambió) y «Ver en Estado», y la fuente pasa a «Aceptado de …». En un turno completado, cada cita lleva «Ver en la fuente» (`CitationSource`). Una limitación va en el bloque Límite de Información (§4.B.3) con «Las notas no lo recogen», seguida de «Fragmentos más cercanos». Un turno fallido muestra solo el motivo en pimentón profundo, nunca la respuesta parcial, y, si es el último, Reintentar como `action-link`; en curso, «Respondiendo…». |
| Fuente de una cita (`CitationSource`) | `features/chat/ui/citation-source` | `action-link` «Ver en la fuente» con `aria-expanded`; solo al pulsarlo se consulta la cita. Debajo, en texto: si la fuente sigue igual, enlace «Abrir el fragmento en «título»» a Fuentes con sus líneas marcadas; si se actualizó, lo dice y enlaza «Ver la versión actual»; si se retiró, «Esta fuente ya no está disponible.». El fragmento citado de arriba no cambia nunca. Desde una cita, la vista de la fuente vuelve con «Volver a la conversación» y nombra lo marcado «Fragmento de la cita». Una región `status` oculta por cita anuncia el estado de la fuente; el texto visible no la lleva. |
| Resolver (`Resolver`) | `features/chat/ui/resolver` | En un turno completado cuya respuesta marca una contradicción, `action-link` «Resolver» bajo la respuesta, con `aria-expanded`, que abre y cierra el formulario. Abre en una zona hundida «Resolver la contradicción» (`h4`) con los fragmentos en conflicto (número mono y título, o el propio dato si es un dato aceptado; cada uno lleva el foco a su cita) y un formulario: «Título», propuesto como «Resolución: » y la pregunta, y «Versión canónica», con el foco al abrir. `action-primary` «Guardar» (`aria-disabled` y «Guardando…» mientras guarda) y «Cancelar», que devuelve el foco a «Resolver»; mientras guarda, ni «Cancelar» ni «Resolver» cierran el formulario. Un error de campo va bajo su campo; otro fallo, en una alerta, con el texto intacto. Guardado, el formulario se cierra y una línea `status` dice «Resolución guardada como fuente canon «título»», con la sesión propuesta si la hay, que las nuevas respuestas la seguirán y enlaza «Ver en Fuentes». «Resolver» sigue ofrecido. |
| Propuestas (`StateWorkspace`) | `features/state/pages/state` | En `/state`, `h2` «Estado» y `h3` «Propuestas» con el recuento pendiente en `folio`. Cada fuente abre un grupo con `codex-rule`: su título (`h4`), sesión y estado de conocimiento; dentro, una fila punteada por propuesta. Sin propuestas, un texto dice cómo llegan y enlaza a Fuentes. Cargando, error, lista sin actualizar y sin conexión en directo se dicen en texto; una región `status` oculta anuncia lo que cambia. |
| Propuesta (`ProposalRow`) | `features/state/ui/proposal-row` | `article` con la entidad propuesta (`h5`) y su tipo en mono; la clave en mono pimentón profundo con el valor propuesto en 600 y, si el destino ya tiene uno, «Valor actual» en tinta secundaria. «Guardar en» es un único `select` que reúne fusionar, crear y elegir: si el servidor reconoce una entidad lo dice («Parece **Mirela Vos**.») y es la opción inicial; si no, lo es «Entidad nueva: …». Aceptar, Editar y Rechazar son `action-link`; Editar abre clave, valor y destino (con nombre y tipo si la entidad es nueva) en una zona hundida, con cada error bajo su campo. Al decidirla, la fila desaparece y el foco pasa a la propuesta vecina o al título de la sección. |
| Cita del estado (`StateCitation`) | `features/state/ui/state-citation` | Filete izquierdo `border-strong`, localizador en mono y fragmento en cursiva recortado a cuatro líneas. «Abrir el fragmento en «título»» lleva a sus líneas marcadas en Fuentes, con «Volver al estado»; si la fuente se actualizó lo dice y enlaza a la versión actual, sin líneas; si se retiró, «Esta fuente ya no está disponible.». |
| Entidades (`EntityList`) | `features/state/ui/entity-list` | Bajo las propuestas, `h3` «Entidades» con el recuento en `folio`, un aviso en pimentón profundo con los datos por revisar y el campo «Filtrar por nombre», que busca en nombres y alias sin mayúsculas ni acentos. Un grupo con `codex-rule` por tipo (`h4`: PNJ, Lugares, Facciones, Objetos) y una fila punteada por entidad. Sin entidades, un texto dice que se crean al aceptar propuestas. |
| Entidad (`EntityRow`) | `features/state/ui/entity-row` | `article` con el nombre (`h5`), «También: » y sus alias, y Editar entidad y Borrar entidad como `action-link`, que abren su formulario (alias uno por línea) o confirmación en una zona hundida. Debajo, un dato por clave; sus valores anteriores quedan en un `details` «Valores anteriores de ubicación (1)». |
| Dato (`FactRow`) | `features/state/ui/fact-row` | Clave en mono pimentón profundo y valor en 600 (en tinta secundaria si está superado), con sesión, estado de conocimiento y «editado». «Ver la cita» abre y cierra su `StateCitation` con el título de la fuente. Si la fuente cambió, el motivo va en texto («Revisar: …») con Mantener y, si se actualizó, Re-citar, que dice «Buscando en la fuente…» mientras espera. Editar y Borrar abren una zona hundida; el foco vuelve a la acción o pasa al dato vecino. |
| Cambios de estado de una fuente (`SourceProposals`) | `features/state/ui/source-proposals` | En la fila de una fuente, bajo sus datos y aparte de sus acciones. Si puede proponer, `action-link` «Proponer cambios de estado», con el coste aproximado en neuronas en mono cuando pasa de 50 KB; mientras se lee la nota, el progreso en texto ocupa su lugar y recibe el foco; si falla, el motivo en pimentón profundo y «Reintentar las propuestas». Las propuestas pendientes son un enlace a Estado con su número. Sin número de sesión o por encima de 200 KB, un texto secundario dice qué hacer. Una región `status` oculta anuncia el final de cada lectura. |
| Notion (`NotionView`) | `features/sources/ui/notion-view` | Tercer `details` de Fuentes, «Notion», que se carga al abrirlo por primera vez. Sin token, solo un texto. «Página raíz» (`h3`): sin raíz, el campo del enlace en mono con la nota de «•••» → Conexiones y `action-primary` «Guardar y sincronizar»; con raíz, su título como enlace a Notion y «Cambiar raíz» (`action-link`, `aria-expanded`) que abre el mismo campo. Si el cambio quitaría fuentes, la confirmación sustituye los botones del formulario («Cambiar y sincronizar» y «Cancelar»). «Sincronización», separada con `codex-rule`: el progreso en mono («Leyendo páginas: 27 de 64», «Aplicando cambios») con «Puedes salir de esta pantalla»; al terminar, la hora en mono pimentón profundo y el resumen con cada recuento en mono; incompleta o fallida, el motivo en pimentón profundo. «Sincronizar» queda `aria-disabled` mientras hay una en curso. «Avisos» y «Páginas excluidas» (con «Incluir de nuevo») son listas punteadas con su recuento en `folio`. Al final, el `details` de la guía con el mensaje para el agente y «Copiar mensaje». Una región `status` oculta anuncia cada cambio de estado de la sincronización, no cada página. |
| Fechas | `formatCampaignDate` | Fecha corta en español y UTC (`29 oct 2026`) dentro de `<time datetime>`, en mono pimentón profundo. |

### Reglas de la marginalia

1. El margen solo lleva datos, localizadores, rúbricas y navegación de sección; nunca decoración sola.
2. Cada nota del margen se alinea con lo que anota (cabecera, fila, párrafo, fragmento) y en el DOM va junto a ese contenido, de modo que el orden de lectura siga siendo correcto.
3. En móvil la marginalia pasa al flujo: la rúbrica encima de su contenido y la cita debajo. Nada queda accesible solo al pasar el ratón.
4. Texto del margen en Newsreader (rúbricas, etiquetas) o Plex Mono (datos), en pimentón profundo o tinta secundaria, siempre por encima de AA.
5. Solo se pinta un hueco cuando su bloque existe. Usos previstos: estado y fecha de cada fuente (04A), localizador de cada fragmento (05A), rúbrica de evidencia y cita de cada párrafo (06).

### Extensiones para el craft pass (#17)

- **Dónde:** viñeta del frontispicio del registro (columna de margen o banda bajo el filete doble) y estados vacíos. En móvil se reduce o se omite. Sin arte por campaña hasta que esa capacidad tenga alcance propio.
- **Formato:** imágenes exportadas (Dither Boy / Script Slayer) a 1 bit con transparencia, PNG o SVG; el ASCII se exporta como imagen, nunca como texto vivo.
- **Color:** `mask-image` con `background: var(--dither-illustration-color)`, para recolorear con tokens sin reexportar.
- **Render:** `image-rendering: pixelated` a escala entera, medidas fijas (sin saltos de layout), `aria-hidden` y `pointer-events: none`.
- **Textura:** una sola familia por página (grano de papel con `--paper-grain-opacity`); el tramado de una imagen pertenece a la imagen.

### Patrones futuros (documentados, no implementados)

Se implementan en el bloque que posee su capacidad, nunca como controles deshabilitados de relleno: `OracleVerdictCard` (06), `MarginaliaColumn`, ilustración de frontispicio y textura (#17). Ver `docs/11-backlog.md`.

#### A. Frontispicio

Cabecera alineada a la columna de lectura: dato en el margen, título Cinzel con filete doble y entradilla con capitular. El craft pass (#17) puede añadir ilustración dither o grabado como acento en el margen o bajo la cabecera, oculta del árbol accesible.

#### B. Veredicto del Oráculo (bloques condicionales según evidencia)
No es obligatorio mostrar los tres bloques en cada respuesta. Se muestran solo los que correspondan a la evidencia recuperada.

1. **Hecho Canónico** (`border-l-2 border-pimenton`): solo hechos que las fuentes acrediten como ocurridos; una nota de preparación no basta. Resaltados de entidad en negrita `text-pimenton-deep`.
2. **Asimetría en Mesa** (`bg-amber-hidden/10 border-l-2 border-amber-hidden`): solo cuando las fuentes acrediten la diferencia entre conocimiento del DJ, jugadores o PJ. La ausencia de una mención no demuestra desconocimiento.
3. **Límite de Información** (`bg-ink-primary/5 border-l-2 border-ink-tertiary`): transparencia epistémica donde las notas no detallan el hecho, sin inventar datos.

#### C. Consulta (entrada del oráculo)
Campo `field-input` con la consulta en Newsreader y una `action-primary`.

#### D. Citas y atribución a archivos
- Nombre de archivo: `font-mono text-sm text-pimenton-deep font-semibold`.
- Fragmento citado: `font-serif italic text-ink-secondary`.
- Localizador: `font-mono text-sm text-ink-secondary` (`L. 84`, `Fol. 14v`), solo si existe (§5).

---

## 5. Evidencia y localizadores reales

- La presentación no determina canon ni conocimiento de los jugadores. Si el estado es desconocido, debe conservarse como tal. Las contradicciones no se convierten en un veredicto definitivo.
- Los ejemplos de campaña, folios y líneas de este documento son ilustrativos, no datos ni localizadores que deban generarse para decorar.
- Mostrar líneas, folios o secciones únicamente si existen en la fuente y se conserva una correspondencia verificable con el fragmento.
- Para Notion: página y encabezado, con enlace cuando esté disponible. Para Markdown: archivo, sección y líneas solo si se conservan. Para texto pegado: título y fragmento; no inventar paginación.
- Las citas abren el fragmento de la fuente de esa campaña. Si una fuente histórica no está disponible, indicarlo; nunca redirigir silenciosamente a otra versión o contenido sin explicarlo.

## 6. Arquitectura de información y estados

Se mantiene el [primer enfoque de workspace e ingesta](docs/12-workspace-and-ingestion-ux.md): selector/creación de campaña y secciones Chat / Fuentes. La estética de oráculo no incorpora funcionalidades nuevas ni cambia el alcance.

Cada flujo define inicial/vacío, carga, éxito, validación, error recuperable y deshabilitado/solo lectura cuando corresponda. Fuentes incluye progreso por documento, fallos parciales, reintento y actualización fallida con versión anterior disponible. El chat sin fuentes enlaza a ingesta; si hay fuentes disponibles puede consultarlas mientras otras se procesan. Los resultados tardíos de otra campaña no aparecen en la activa.

## 7. Responsive

- En escritorio, navegación/selector, contenido y referencias marginales mantienen una jerarquía clara sin competir por anchura.
- En móvil, la navegación puede plegarse pero el selector y Chat / Fuentes siguen accesibles. Referencias y marginalia pasan al flujo de lectura o a un panel accesible; ninguna evidencia queda disponible solo al pasar el ratón.
- Reorganizar filas de fuentes como tarjetas o filas adaptadas, conservando estado y acciones. Evitar desbordamiento horizontal de la página; el contenido que lo requiera dispone de desplazamiento localizado.
- Los títulos monumentales y su tracking se adaptan al espacio; no fuerzan cortes ni reducen el contenido funcional a texto diminuto. El compositor no tapa mensajes, citas o acciones al abrir el teclado.
- Concretar medidas, breakpoints y composición de cada pantalla antes de su slice; este documento fija prioridades y comportamiento.

## 8. Accesibilidad

- HTML semántico, encabezados ordenados, etiquetas y nombres accesibles para controles; navegación completa por teclado y foco visible.
- Gestionar foco en diálogos/paneles, devolverlo al control de origen al cerrar y evitar trampas de teclado. Asociar errores a sus campos.
- Anunciar cambios de estado de ingesta y respuesta de forma moderada, sin leer cada token o actualización irrelevante.
- Estado, canon, asimetría y errores utilizan texto y/o iconos además de color. La textura y marginalia decorativas no interfieren con lectura ni puntero y se excluyen del árbol accesible.
- Verificar contraste de texto, controles y foco en sus combinaciones reales. Los tokens son una base visual, no una garantía de contraste. Si una combinación falla, utilizar una variante de tinta con contraste suficiente y registrar el ajuste semántico sin reinterpretar la paleta.
- Los tamaños de 9–10 px de los ejemplos son referencias estilísticas, no mínimos obligatorios. Metadatos, citas y acciones deben ser legibles, permitir zoom/reflujo y disponer de objetivos táctiles cómodos.
- Respetar reducción de movimiento; no hacer depender ninguna información de animaciones. Mantener alternativas de fuente y lectura usable durante su carga.

## 9. Regla de implementación y decisiones pendientes

Antes de implementar una pantalla, revisar este documento, el flujo UX y la pantalla existente más cercana. Preparar y verificar campos, copy, estados, composición, tokens, componentes, responsive, teclado y movimiento, y pasar `docs/conventions/frontend-design-review.md`.

Copy visible en español, en registro práctico de mesa (ADR-005). La estética monumental es visual; los verbos son llanos ("Crear campaña", no "Consagrar campaña").

Resuelto por #8: carga tipográfica, mapeo a Tailwind v4, contraste verificado, superficies, foliación y primitivas actuales. Pendiente por slice: composición, medidas y breakpoints de cada pantalla futura; textura, ilustración y ajuste óptico pertenecen al craft pass (#17). Light-first no exige modo oscuro en la PoC. La semántica de evidencia y los contratos se cierran según los bloqueos del roadmap.
