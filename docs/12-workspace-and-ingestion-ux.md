# 12 — Workspace and Ingestion UX: First Approach

**Status:** Accepted initial approach; 04A specified on 2026-11-11; later slices pending.  
**Date:** 2026-09-13

This defines the initial product flow, not a final visual design or an executable API contract. Apply the roadmap Definition of Ready before implementing each slice.

## Workspace

A persistent campaign selector, with minimal campaign creation, scopes two sections: **Chat** and **Sources**. On smaller screens the selector remains accessible through navigation. Switching campaigns changes sources and conversation context; late responses from the previous campaign must never appear in the newly selected campaign. Conversation persistence, history and handling unsent drafts remain explicit pre-chat decisions.

### Block 01 implementation boundary

Block 01 delivers campaign creation/selection and URL-scoped Chat and Sources shells only. The shells resolve the campaign from `/campaigns/{campaignId}/chat` or `/campaigns/{campaignId}/sources`, show explicit loading, invalid-ID and not-found states, and state that their future capabilities are unavailable. They do not render query, upload, paste, import, source-management, retry or progress controls. The workflow below remains the accepted approach for Blocks 04A–06; it is not available in the Block 01 shells.

- **Chat:** ask questions, read source-backed answers and open the cited source fragment.
- **Sources:** add content, inspect processing state, update and remove sources.
- No campaigns: offer campaign creation.
- No available sources: show “Añade fuentes para consultar esta campaña” with an action to Sources.
- Some sources available: allow queries over those sources while showing that remaining imports are processing.

## Entry methods and sequence

| Entry | Delivery | Boundary |
| --- | --- | --- |
| Multiple .md/.txt files | 04A | Preserve Markdown headings for structural chunking |
| Pasted text | 04A | Reuse canonical-document processing; collect a source title |
| Notion import | 04B | Configure root per campaign; reuse the same downstream pipeline (Notion view, below) |
| PDF / DOCX | Deferred | Requires extraction and layout/table handling decisions |
| ZIP of Markdown | Deferred | Add only when bulk folder/export import is needed |

Do not render unfinished methods as working actions. Do not silently accept unsupported formats.

## Import flow

1. Open Sources → Add content within a selected campaign.
2. Choose an available entry method; select files, paste text or configure Notion.
3. Review detected documents: title, origin/format, optional content category, knowledge status and destination campaign. The browser reads the files, validates extension, size and UTF-8, proposes a title from the first heading or the file name, and computes each content hash; the server only reports which hashes already exist in the campaign. Invalid files are shown and not sent. Duplicate content is flagged and excluded by default. The server validates everything again on import (`06`).
4. Confirm import. Bind the operation to that campaign even if the user later navigates elsewhere.
5. Show progress per document, then availability or an actionable error and retry.

Content categories: session notes, preparation, characters/places, general reference; optional/unclassified is valid. Category is not knowledge status: session notes do not prove an event occurred or that players discovered a fact. Unknown knowledge status must remain possible. From block 06 a source can be marked Canon from Editar datos (US-05). The session number is not asked for at review or paste: the server proposes it from the frontmatter or the title, and the operator corrects or clears it in Editar datos (`03`).

## Progress and source list

User-facing stages show only steps that exist: **En cola → Procesando → Disponible**, with **Error** and Reintentar (decided 2026-11-11; this replaces the earlier Reading → Preparing → Indexing → Available proposal). 05A adds an indexing stage only if its lexical index is not built in the same transaction as the chunks. 05B adds embedding as a separate stage after **Disponible** (decided by the maintainer on 2026-12-11): the source stays available and searchable by text while its semantic search is prepared, and a failed embedding shows its own error and Reintentar without marking the source as failed. A pending or finished embedding shows nothing: it takes seconds and nothing the operator can use depends on it before Chat (06). Jobs follow ADR-009 and progress streams over SSE (ADR-010). Partial batch failure must preserve successful documents and identify failed ones. Expose useful errors without provider credentials or private internal payloads.

Rows show title, origin, state, session number when it has one ("Sesión 3"), last successful update and available actions: inspect, update, edit metadata (title, category, knowledge status including Canon, session number), remove; retry after failure. The inspect action arrives with 05A, together with fragment and locator display. Show pending/failed updates distinctly from the availability of an older indexed version. Use accessible status announcements, keyboard navigation and loading/empty/error/success states. Colour alone does not communicate status.

## Update and removal semantics

- Updating an existing source replaces its indexed version rather than creating a duplicate source. A normal new import is not automatically an update solely because its filename matches.
- Keep the previous usable indexed version while preparing a replacement. Publish a complete successful replacement atomically for retrieval; a failed update leaves the old version usable.
- An update is started explicitly from the source's row. Content identical to the published version changes nothing. After a successful publication the superseded version is deleted; no history is kept.
- Removing a source excludes it from future retrieval and answer generation, and wins over any job still processing it. Its content is deleted and a tombstone remains (`03`). Behaviour against an in-flight query is decided with 05A.
- Existing conversation citations indicate when a source is no longer available; do not silently resolve them to unrelated content. Historical citation resolution after an update is a pre-06 decision.

## Acceptance scenarios to expand per slice

- Switching A → B never exposes A's conversation, source list or late query/import responses in B.
- Missing/unknown campaign prevents import and querying; active jobs retain the campaign selected at confirmation.
- Importing supported files/text produces individually visible results; unsupported files get explicit feedback.
- A partial batch failure permits retrying failed items without duplicating successful documents.
- Available sources can be queried while other imports continue; no-source chat links to ingestion.
- A failed replacement leaves the previous version retrievable; successful replacement does not combine old and new chunks.
- A removed source is excluded from subsequent retrieval; historical citations show unavailability when appropriate.

## Open decisions and gates

Before **01**: campaign creation fields, selector/navigation behaviour, minimal layout/tokens and screen states.

Before **04A**: recorded on 2026-11-11 in `02` (US-02), `03` (Source), `06` (Sources), `07` and ADR-008 to ADR-011. The inspect action moved to 05A. Readiness is tracked in `10`.

Before **05A** also: what inspecting a source shows (text, fragments, locators) and its contract.

Before **05A**: search lives in a search box at the top of the Sources page; its results replace the source list while searching (decided 2026-12-10, US-03). Result fragment and locator display, and how a result opens its source, are 05A design decisions.

Before **04B**: decided on 2026-12-10 (US-06): one installation token and one root page per campaign, manual Sincronizar, and a source is removed when its page is deleted or leaves the root. Decided on 2026-12-21 and 2026-12-23 (#105, US-06): traversal, rendering, metadata, limits and the contract (`03`, `06`); the view and the guide below. No OAuth or multiuser subsystem is implied. Final screen design follows DESIGN.md in its slice.

Before **06**: several persisted threads per campaign, titled by their first question, renamable and deletable; follow-up questions use the thread; Resolver creates a canon resolution from a contradiction (decided 2026-12-10, US-04/US-05). Drafts persist per thread in the browser tab; citations keep their text and report later updates (US-04). Decided on 2026-12-12 (#69): a draft lives in memory, keyed by campaign and thread (a new conversation without a thread yet has one draft per campaign), so it survives switching thread, section or campaign and is lost on reload, as US-04.10 asks (`sessionStorage` would survive a reload). Sending the first question of a new conversation creates its thread. Switching thread or campaign stops showing a streaming answer but does not stop it: the answer finishes on the server and is there on return. A citation opens the kept fragment with its source, knowledge status and session; an updated source adds a link to its current version, a removed one says it is no longer available (`06`). Sentences without a citation never reach the operator (`05`). Final screen design follows DESIGN.md in slice 5. A third section, State, arrives with block 06B (US-08). Decided on 2026-12-14 (#69, slice 6a): a completed turn whose answer marks a contradiction (`05`) shows Resolver under the answer. It opens a form inside the turn with the fragments in conflict (the citations in the turn's `contradiction`, each opening like any citation), a title and the canonical version, both required. The title is prefilled as «Resolución: » plus the question; when that passes 120 characters it is cut at the last space that leaves room for «…» (at a character boundary, never inside a surrogate pair, when there is no space) and ends with «…». Guardar creates a pasted source in the same campaign with knowledge status canon and no category (`POST /sources/pastes`); as for any paste, its session number is proposed from the title (`03`). While saving, Guardar is disabled. A field error (`source_title_invalid`, `source_empty`, `source_too_large`, `source_encoding_invalid`) shows beside its field, and any other failure shows a recoverable message; the form stays open with its text. Once saved, the form says the resolution was saved, with its session number when one was proposed, links to the Sources list, where the source's Editar datos corrects it, and says that new answers will follow it once it is processed. The answer already given does not change; asking again uses the resolution (US-05.3). Resolver stays offered on that turn, after saving and after a reload: saving again creates another source. Cancelar closes the form; its text is not kept as a draft. Response transport is SSE (ADR-010). Final visual direction belongs in DESIGN.md.

Before **06B**: decided on 2026-12-14 (#90, US-08). A third section, Estado, sits beside Chat and Sources at `/campaigns/{campaignId}/state`. It has two parts. **Propuestas** lists pending proposals by session and source; each shows the entity and kind, the key, the previous value when there is one, the proposed value and its citation, which opens like a Chat citation. When the server matched an entity it says «Parece Mirela Vos» and offers to merge into it or create a new entity; otherwise it offers to create one or pick an existing entity. Aceptar takes the proposal as it is; Editar opens key, value, entity and kind in place before accepting; Rechazar drops it. **Entidades** lists entities by kind with a name filter; an entity shows its aliases and its current facts with value, session and citation, marked «editado» when the GM changed them and «revisar» when flagged, with Mantener, Re-citar (updated sources only, up to 200 KB) and Borrar; superseded values show under each key as history. The GM can rename an entity, edit its aliases and kind, edit a fact's key or value, and delete facts and entities, each delete confirmed. In Sources, an occurred or canon source with a session number and a published version offers «Proponer cambios de estado» and shows its proposal run (queued, running, failed with Reintentar) and its number of pending proposals, linking to Estado; a source over 50 KB, which does not propose on its own, shows the action with its approximate cost in neurons (`05`); one over 200 KB has no action and says to split it (US-08); an occurred or canon source without a session number says it needs one to propose state. A source that becomes occurred or canon, or gains a session number, after its version was published does not propose on its own; it offers the action. Empty, loading and error states are explicit. Final screen design follows DESIGN.md in slice 4. In Chat, a citation of an accepted fact (US-08.6, slice 5) shows the fact first, as «Mirela Vos · ubicación: Puerto Gris» with «editado» when the GM edited it, then the note it was accepted from, as any citation does, and a link to Estado.

## Notion view (04B)

Sources → Añadir contenido offers Notion beside files and text. It opens a Notion view inside Sources, at the same route, that shows:

- **Without a token:** that the installation has no Notion integration and that the maintainer configures it (`09`); nothing else is offered.
- **Root:** a field for the root page's Notion link, with a short note that the page and its subpages must be shared with the «Lorekeeper» integration through «•••» → Conexiones. Guardar y sincronizar saves it and starts a sync. With a root, the view shows its title, a link that opens it in Notion and Cambiar raíz. Changing the root when the campaign has Notion sources asks first: «Hay N fuentes de Notion. Las que no estén bajo la nueva raíz se quitarán al sincronizar.», with Cambiar y sincronizar and Cancelar. A root that cannot be read says to share it with the integration; a database link says to choose a page.
- **Sincronizar** and the last sync: «Leyendo páginas: N de M» while a run reads, where M grows as pages are found, then «Aplicando cambios» while it writes them; the operator can leave the screen and the run continues. Then the time of the last sync and its summary: new, updated, unchanged, removed, excluded and «sin texto» pages. An incomplete sync says that some pages could not be read and that nothing was removed. A failed one shows its error and Sincronizar again. Sincronizar is disabled while a run is queued, reading or applying. A root over 500 pages fails before changing anything and says to split the campaign.
- **Warnings** per page, by title: unsupported content (for example «2 imágenes, 1 ecuación»: an image keeps only its caption), too large (more than 1 MiB of text; split the page), became empty (the previous text is kept), still processing (it updates at the next sync), not readable (its source is kept), and a database or synced block that Notion does not return, such as a linked database view, which is skipped.
- **Excluded pages:** the pages the operator removed while they stay under the root, each with Incluir de nuevo; it is imported at the next sync.

In the source list, a Notion source shows its origin as Notion, has no Actualizar contenido action (its text changes only through Sincronizar) and keeps Editar datos and Eliminar. Editing its title, status or session number keeps that value: Sincronizar stops writing that field. Eliminar says that the page will not be imported again until it is included from the Notion view. New and updated pages show the usual progress (**En cola → Procesando → Disponible**). A source that a sync created does not propose state on its own; it offers «Proponer cambios de estado» as Sources already does. Empty, loading and error states are explicit.

## Organising a campaign in Notion for Lorekeeper

Lorekeeper reads any Notion layout; these recommendations only make answers and citations better. The guide is shown from the Notion view and kept here.

- **One root page per campaign**, shared with the «Lorekeeper» integration. Everything under it is imported, and nothing outside it.
- **One page per topic.** Each page becomes a source, and its text excludes its subpages, so a session, a place or a character works best as its own page. Keep each page under 1 MiB of text; split longer ones.
- **Headings** split the text into the fragments that answers cite: use them for scenes, places and topics inside a page.
- **Sessions:** in the title («Sesión 12: El puente») or in a number property `Sesión`. A database of sessions works well: Lorekeeper reads every row as a page.
- **Preparation and played sessions:** a select property `Estado` with the options Preparación and Ocurrido sets the knowledge status. Canon is set only in Lorekeeper.
- **Plain text over media:** images import only their caption, and files, embeds, bookmarks and equations do not import. Write down in text what matters at the table.
- **Relations** between databases are written as the titles of the related pages under the same root, so they help. Formulas, rollups and people are not read.
- **Mentions and links** keep their text but are not followed: a page outside the root is not imported because a page mentions it.
- At most **500 pages** per root; a larger campaign is split into several campaigns or roots.

A message the maintainer can give their own agent to review the campaign against this guide:

> Estoy preparando mi campaña de rol en Notion para importarla en Lorekeeper, una herramienta que responde preguntas citando mis notas. Revisa la estructura de la página raíz de la campaña y sus subpáginas y propón cambios, sin aplicarlos, según estas pautas: una página por sesión, lugar, personaje o tema; títulos de sesión con la forma «Sesión N: …» o una propiedad numérica `Sesión`; una propiedad de selección `Estado` con Preparación u Ocurrido; encabezados para separar escenas y temas dentro de una página; el texto importante escrito como texto y no solo en imágenes, archivos o enlaces incrustados; páginas de menos de 1 MiB de texto; y como mucho 500 páginas bajo la raíz. Dime qué páginas incumplen cada pauta y qué cambiarías primero.

## Roadmap mapping

**01:** campaign creation/selection and workspace navigation.  
**04A:** Sources with Markdown/text upload and pasted text.  
**05A:** campaign-scoped lexical search over available sources, showing fragments and real locators without AI answers.  
**04B:** the Notion view, sync and Notion sources in the source list.  
**06:** Chat, grounded answers and citations.  
**06B:** Estado: proposals, entities and facts, and proposing from Sources.  
**08:** complete-flow verification and deployment access gate.

Plan both sections and their states early; implement behaviour only in its ready block. This first approach does not mark any implementation block ready or complete.

## Adopted visual system

[DESIGN.md](../DESIGN.md) adopts Codex Lithographica. Canonical-fact and table-knowledge blocks are conditional on explicit evidence, not mandatory answer sections. Citation lines/folios must be real traceable locators; otherwise use the source title, heading and fragment. Existing workspace, responsive, accessible interaction and lifecycle rules remain applicable.
