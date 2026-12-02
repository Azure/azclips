## Context

See [proposal.md](proposal.md). The design document is a short conceptual overview; the implemented demo now exports current VM customization inputs and deploys a freshly composed template through Azure CLI.

## Goals / Non-Goals

**Goals:** explain the actual TypeSpec-to-deployment path in simple language with text diagrams.

**Non-Goals:** change code, rename the document URL, rewrite detailed historical evidence, or alter the user's demo-guide edits.

## Decisions

- Keep the existing filename to preserve links; change the title and role to the POC overview.
- Separate intended architecture, offline generation/examples, and the current live path.
- Describe the generated schemas accurately: they support mapping/qualification, while the pinned Bicep compiler uses its own resource-type catalogue.
- State that live composition reuses bindings/logic rather than the offline compiled template, and that actual parameter values bypass current Bicep compilation.
- Link to existing implementation and runnable-demo documents rather than duplicate commands or real run identifiers.

## Risks / Trade-offs

- Readers could mistake design goals for completed product behavior -> label current implementation and remaining boundaries explicitly.
- Documentation could imply secrets are saved or commands are replayable -> explain memory-only parameters and the short-lived loopback endpoint.
