# Workbench documentation

Use the task table to find the owner of each current contract or procedure. Retained specs cover
unfinished requirements or decisions needing a separate home; evidence records preserve what was
exercised at a particular revision. Neither replaces current instructions.

| Task | Start here / current owner |
| --- | --- |
| Use the collection | [Collection guide](collection.md) |
| Browse the tenant-effective gem reference | [Gem reference guide](gem-reference.md) |
| Curate the shared gem reference as a service admin | [Shared curation guide](gem-reference-curation.md) |
| Review reference-library release coverage and limits | [Gem reference acceptance](gem-reference-acceptance.md) |
| Plan and resume a supplier purchase | [Purchase order drafts](purchasing.md) |
| Configure accounting policies, accounts, and roles | [Accounting setup](accounting.md) |
| Read or decode downloaded files | [CSV and ZIP formats](collection-export.md) |
| Initialize a developer checkout | [Canonical setup](setup.md) |
| Run Windows localhost QA | [Local self-host](operations/local-self-host.md) |
| Deploy publicly on Linux | [Public self-host deployment](operations/self-hosted-deployment.md) |
| Deploy or update Azure | [Ordered Azure entry point](operations/azure-deployment.md) |
| Assess production acceptance | [Current acceptance matrix](operations/production-readiness.md), [dated evidence](operations/deployment-verification.md) |
| Change the schema | [Migration procedure and compatibility matrix](operations/database-migrations.md) |
| Identify SQL authorities | [Database-principal matrix](operations/database-principals.md) |
| Configure blobs, SMTP, workers and retention | [Provider runbook](operations/blob-and-service-providers.md) |
| Configure hosted native backups | [Azure native backup](operations/azure-native-backup.md) |
| Use optional custom online collection or reviewed manual recovery | [Online backup and recovery](operations/online-backup-recovery.md) |
| Perform strict offline restore | [Database backup and restore](operations/database-backup-restore.md) |
| Understand current technical contracts | [Architecture](ARCHITECTURE.md) |
| Change or consume an API | [API lifecycle and compatibility](api-lifecycle.md) |
| Evaluate security boundaries | [Threat model](security/data-identity-threat-model.md), [browser security](operations/browser-security.md) |
| Understand product direction | [Vision](VISION.md), [design principles](DESIGN-PRINCIPLES.md) |
| Apply current visual values | [DESIGN.md](../DESIGN.md) |
| Find historical design decisions | [Specs index](specs/README.md), [collection design records](collection.md#design-records) |
| Find client implementation decisions | [Session and navigation](adr/client-session-and-navigation.md), [Editing and transport](adr/client-editing-and-transport.md), [Form and layout constraints](adr/client-form-and-layout-constraints.md) |
| Audit documentation or retire specs | [Documentation audit policy](documentation-audits.md) |
| Contribute and verify a change | [Contributing](../CONTRIBUTING.md), [development workflow](development-workflow.md) |

## Current direction

Vision and design principles own product intent. Architecture owns the implemented technical
contracts. DESIGN.md owns visual values; [design references](design/README.md) and
[experimental navigation](design-ideas/README.md) retain their distinct reference roles.
See the [original navigation decision](specs/2026-09-09-refined-navigation.md) for interaction
rationale and [authenticated navigation](../DESIGN.md#authenticated-navigation) for the
current desktop material and layout.

## Change specifications

[Specs](specs/README.md) retain distinct requirements and decisions. Completed designs are distilled
into maintained guides when a separate spec no longer helps. Implementation does not turn
an old verification record into fresh evidence. The [original production audit](operations/evidence/2026-09-06-production-audit.md)
is historical context for the current acceptance matrix. The [cost worksheet](operations/deployment-costs.md)
retains its own measurement and pricing limits.

Local [test iteration](../CONTRIBUTING.md#focused-local-iteration),
[concurrent verification](../tests/ci-verification.md) and
[forwarded metadata trust](operations/azure-deployment.md#trust-tls-and-readiness-acceptance) remain distinct decisions.

## Still to be decided

Service plans, prices, feature packaging, detailed future workflows and measured scaling thresholds
require their own evidence and focused decisions. Current collection capabilities are described in
the collection guide; their existence does not establish accounting or commerce workflows.
