# Architecture Decision Records

> **Purpose:** Define when a compact decision log entry is enough and when a detailed ADR is required.  
> **Read when:** Recording or researching a durable architectural choice.  
> **Related:** [../DECISION_LOG.md](../DECISION_LOG.md), [ADR_TEMPLATE.md](ADR_TEMPLATE.md)  
> **Do not auto-load:** Routine task history and changelog entries.

Use only the compact decision log for clear choices with short consequences. Create a detailed ADR for:

- identity/effective-user strategy;
- deployment platform change;
- analysis-state schema or migration model;
- engine-adapter boundary;
- security authority/cache isolation;
- persistence or export architecture with meaningful alternatives;
- adoption of a major framework that constrains future design.

Name: `ADR-NNN-title.md`. Once accepted, do not rewrite history; add superseding decisions.
