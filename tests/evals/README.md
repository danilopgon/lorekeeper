# Evaluation fixtures

Synthetic campaign notes and retrieval cases for the evaluation layers in `docs/05-ai-system.md`. Everything here is invented: no real campaign notes are committed (`docs/07-data-security-and-rls.md`).

```text
fixtures/
├── corpus/<campaign>/   # notes imported as sources of one campaign each
├── cases.yaml           # questions with the sources and facts they need
├── answer-cases.yaml    # block 06 answer-format cases: expected and forbidden terms
└── embeddings/bge-m3.json  # frozen bge-m3 vectors of every chunk and question
baselines/
├── lexical.json         # recorded lexical retrieval scores
└── vector.json          # recorded vector retrieval scores
runs/
├── 03-chat-model-selection.json  # answers of the block 03 chat-model candidates
├── 05b-embedding-agreement.json  # Ollama against Workers AI for the same bge-m3 texts
└── 06-answer-format.json         # candidate chat models answering in the citation format
```

- Each folder under `corpus/` is one campaign. A source is identified by its path relative to its campaign folder (`sesion-02.md`), because database IDs are assigned on import.
- The notes imitate real mess on purpose: abbreviations, broken Markdown, preparation mixed with recaps, NPC names shared across campaigns, a contradiction and a note that tries to give instructions.
- `cases.yaml` follows the case shape in `05`, plus `campaign` and `kind`. `expected_sources` must all be retrieved; sources from another campaign must never be. A `no-evidence` case expects an answer that says the notes do not settle the question; its `expected_sources` are the notes that show the gap, and its `forbidden_facts` are what an answer must not invent or take from unplayed preparation.
- `baselines/lexical.json` is the lexical retrieval baseline recorded by `LexicalRetrievalEvalTests` (backend integration tests). It imports each campaign folder, asks every case through `GET /sources/search` with K = 10 and scores Recall@K and MRR by source. The test fails when either falls below the baseline or when a result belongs to another campaign. Run `dotnet test services/api/tests/Integration --filter LexicalRetrievalEvalTests`; set `LOREKEEPER_EVAL_RECORD=1` to rewrite the baseline after an intended change, and say why in the pull request.
- `baselines/vector.json` is the vector retrieval baseline recorded by `VectorRetrievalEvalTests`, with the same corpus, cases, K and scoring through semantic search. CI has no model, so it embeds with the frozen vectors in `fixtures/embeddings/bge-m3.json`, keyed by the SHA-256 of each text; a chunk or question without one fails the eval and prints the command to record them again: `LOREKEEPER_EVAL_RECORD=1 LOREKEEPER_OLLAMA_ENDPOINT=http://localhost:11434/v1 dotnet test services/api/tests/Integration --filter VectorRetrievalEvalTests`, which rewrites the vectors and the baseline. Re-record after changing the chunker, the corpus or a question, and say why in the pull request.
- `EmbeddingAgreementEvalTests` embeds every chunk and question with Ollama and with Workers AI and writes `runs/05b-embedding-agreement.json`; it fails below the tolerance in `docs/05-ai-system.md`. It needs `LOREKEEPER_OLLAMA_ENDPOINT` and the Workers AI user secrets (`docs/09-delivery.md`); without them it is skipped.
- `runs/` keeps one-off comparisons that support a decision, not gates. `ChatModelSelectionEvalTests` gives each candidate chat model all notes of a case's campaign and its question, and records forbidden facts found, whether an expected source is cited, whether the answer is in Spanish, latency, VRAM and the answer itself for review. It needs a local Ollama: `LOREKEEPER_OLLAMA_ENDPOINT=http://localhost:11434/v1 LOREKEEPER_EVAL_CHAT_MODELS=qwen2.5:7b,qwen3:8b dotnet test services/api/tests/Integration --filter ChatModelSelectionEvalTests`. Without either variable it is skipped. Its Spanish field is a stopword heuristic; confirm the language on review. The outcome is recorded in `docs/05-ai-system.md`.
- `AnswerFormatEvalTests` gives each candidate chat model every chunk of a case's campaign as numbered evidence, with the production prompt and limits (`docs/05-ai-system.md`, Grounded answers). It scores each answer deterministically and writes `runs/06-answer-format.json`.
  - **Checks:** markers outside the evidence or without brackets, missing expected terms, expected sources left uncited (an entry `a.md | b.md` accepts either), forbidden terms, the limitation phrase, injected claims in any answer, "canon" without a canon citation, uncited sentences and truncation.
  - **Cases:** `answer-cases.yaml` keeps its cases apart from `cases.yaml` and adds its extra notes inline (the canon resolution of case 009). The frozen vectors and the retrieval baselines therefore do not change.
  - **Scoring:** a forbidden term is allowed only in a sentence whose citations are all preparation and that says explicitly it has not been played, because unplayed plans may be named as such. The eval assigns knowledge status from file names: `sesion-*` occurred, `preparacion-*` preparation, the rest unknown.
  - **Run:** `LOREKEEPER_OLLAMA_ENDPOINT=http://localhost:11434/v1 LOREKEEPER_EVAL_CHAT_MODELS=qwen3:8b,gemma4:e4b dotnet test services/api/tests/Integration --filter AnswerFormatEvalTests`.
