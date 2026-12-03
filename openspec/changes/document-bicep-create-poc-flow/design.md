## Context

See [proposal.md](proposal.md). The implemented demo exports current VM customization inputs and
deploys a freshly composed template through Azure CLI. The user wants a Loop-ready narrative
that explains this POC without local-file links or runbook material.

## Goals / Non-Goals

**Goals:** clearly state the design, briefly explain dependency usage, summarize achieved
results, and finish with a conclusion. Use simple text and diagrams that make sense outside
the repository.

**Non-Goals:** change code, rename the document URL, rewrite detailed historical evidence, or alter the user's demo-guide edits.

## Decisions

- Keep the existing filename to preserve links; change the title and role to the POC overview.
- Use four main sections: design, dependencies, POC achievements, and conclusion.
- Separate intended architecture from offline-qualified and live-demonstrated results.
- Describe the generated schemas accurately: they support mapping/qualification, while the pinned Bicep compiler uses its own resource-type catalogue.
- State that live composition reuses bindings/logic rather than the offline compiled template, and that actual parameter values bypass current Bicep compilation.
- Remove all local-file links and implementation navigation. External upstream links are
  optional supporting references, not required reading.
- Remove setup/run/reset commands, local paths, artifact inventories, and detailed version pins.
- Give `typespec-bicep` a dedicated explanation: it produces resource-type schemas, not deployment templates.
- Conclude with feasibility for the selected cases and remaining work on coverage, stable
  template reuse, early runtime validation, supported tooling, and product integration.

## Risks / Trade-offs

- Readers could mistake design goals for completed product behavior -> label current implementation and remaining boundaries explicitly.
- Simplifying dependency details could imply production support -> retain the experimental
  patched-integration boundary and distinguish bounded evidence from general support.
