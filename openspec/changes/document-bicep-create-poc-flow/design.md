## Context

See [proposal.md](proposal.md). The design document is a short conceptual overview; the implemented demo now exports current VM customization inputs and deploys a freshly composed template through Azure CLI.

## Goals / Non-Goals

**Goals:** explain the actual TypeSpec-to-deployment path in simple language with text diagrams,
and provide its dependencies, prerequisites, and run instructions in the same document.

**Non-Goals:** change code, rename the document URL, rewrite detailed historical evidence, or alter the user's demo-guide edits.

## Decisions

- Keep the existing filename to preserve links; change the title and role to the POC overview.
- Separate intended architecture, offline generation/examples, and the current live path.
- Describe the generated schemas accurately: they support mapping/qualification, while the pinned Bicep compiler uses its own resource-type catalogue.
- State that live composition reuses bindings/logic rather than the offline compiled template, and that actual parameter values bypass current Bicep compilation.
- Make the overview independent of implementation/demo guides. Include dependency roles,
  verified version pins, and run/reset commands; use code/upstream links only as supporting references.
- Give `typespec-bicep` a dedicated explanation: it produces resource-type schemas, not deployment templates.
- Distinguish the base integration setup from the separately prepared VM dependency closure;
  document that preparation gap instead of presenting the base restore as a full VM bootstrap.

## Risks / Trade-offs

- Readers could mistake design goals for completed product behavior -> label current implementation and remaining boundaries explicitly.
- Documentation could imply secrets are saved or commands are replayable -> explain memory-only parameters and the short-lived loopback endpoint.
