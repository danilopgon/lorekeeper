# Evaluation fixtures

Synthetic campaign notes and retrieval cases for the evaluation layers in `docs/05-ai-system.md`. Everything here is invented: no real campaign notes are committed (`docs/07-data-security-and-rls.md`).

```text
fixtures/
├── corpus/<campaign>/   # notes imported as sources of one campaign each
└── cases.yaml           # questions with the sources and facts they need
```

- Each folder under `corpus/` is one campaign. A source is identified by its path relative to its campaign folder (`sesion-02.md`), because database IDs are assigned on import.
- The notes imitate real mess on purpose: abbreviations, broken Markdown, preparation mixed with recaps, NPC names shared across campaigns, a contradiction and a note that tries to give instructions.
- `cases.yaml` follows the case shape in `05`, plus `campaign` and `kind`. `expected_sources` must all be retrieved; sources from another campaign must never be. A `no-evidence` case expects an answer that says the notes do not settle the question; its `expected_sources` are the notes that show the gap, and its `forbidden_facts` are what an answer must not invent or take from unplayed preparation.
- The runner that imports this corpus and scores retrieval arrives with block 05A.
