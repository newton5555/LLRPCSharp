# LLRPCSharp Domain Glossary

> Status: V3.0.0 released domain vocabulary. English is authoritative; exact API behavior is defined in [V3 Public API](docs/guides/v3-public-api.md), [ADR 0009](docs/adr/0009-v3-reader-control-boundaries.md), and [ADR 0010](docs/adr/0010-v3-tui-product-boundary.md).

## SDK Control Planes & Resources

- **Reader (`LlrpReader`)**: One SDK facade managing a single logical TCP/LLRP connection, protocol negotiation, keepalive handling, report routing, and a shared operation lock.
- **Managed control plane**: High-level, version-neutral SDK workflows (`ReaderConfiguration`, `InventorySettings`, `InventorySession`, `TagReport`, and standard C1G2 Tag Access) where the SDK compiles and coordinates resources within confirmed session authority.
- **Expert protocol control plane**: Direct protocol-level operations via `reader.RoSpecs`, `reader.AccessSpecs`, and `reader.Protocol` (typed messages or exact raw frames) over the same connection and lock; callers own the lifecycle of expert resources.
- **Reader configuration (`ReaderConfiguration`)**: Device-level writable settings (`QueryConfigurationAsync`, `ApplyConfigurationAsync`, `SetGpoAsync`), separate from read-only peripheral/vendor status (`ReaderStatus`) and inventory definitions.
- **Inventory intent (`InventorySettings`)**: Version-independent description of desired inventory behavior; retained locally and not a device observation.
- **Inventory plan (`InventoryPlan`)**: Version-specific, editable protocol resource definition (one ROSpec and zero or more AccessSpecs), compiled from intent or authored by a caller. Editing a plan does not communicate with the reader.
- **Definition authority**: Responsibility for choosing or editing the protocol resource definition (SDK-compiled vs. caller-authored).
- **Lifecycle authority**: Responsibility for deploying, enabling, starting, stopping, and cleaning up a resource; independent of definition authority.
- **Managed inventory**: An inventory run whose lifecycle is owned by the SDK (`StartInventoryAsync`, `PrepareInventoryAsync` + `StartPreparedInventoryAsync`), whether its definition came from `InventorySettings` or a caller-edited `InventoryPlan`.
- **Expert resource**: A protocol ROSpec or AccessSpec whose lifecycle is controlled directly by the caller or an external client.
- **Attachment (`AttachInventoryAsync`)**: Observing tag reports from an already running ROSpec without acquiring lifecycle authority; disposing the session does not stop the external task.
- **Takeover policy (`ResourceTakeoverPolicy`)**: Explicit conflict-resolution rule for managed deployments. `PreserveForeign` (default) preserves unclaimed resources; `ReplaceAll` explicitly authorizes destructive deletion of all standard ROSpecs/AccessSpecs (ID `0`). A fixed ID such as `14150` or `14151` never proves ownership by itself.

## Four State Contracts & Lifetimes

- **`DesiredSettings` (Desired)**: Locally retained requested configuration/inventory intent; not proof of device deployment.
- **`AppliedInventory` (Applied)**: The last confirmed SDK deployment claim and resource identity (exposing `SourceSettings` when compiled from intent); invalidated by disconnect, unknown-effect expert writes, or partial failures.
- **`ResourceObservation` (Observed)**: Device resource snapshot obtained from protocol responses/events (`ObserveResourcesAsync`), carrying explicit freshness and nullable `HasForeignResources`. Reading does not reclaim ownership.
- **`RuntimeState` (Runtime)**: Coherent local operation and resource execution mode; not a copy of desired configuration.
- **Resource capacity**: Device-reported maximum count of persisted ROSpecs/AccessSpecs; distinct from concurrent execution capability and logical ownership.
- **Reconciliation**: Comparing known Desired, Applied, and Observed state; not synonymous with re-deployment.
- **Projection**: Mapping protocol facts or reports into version-neutral SDK models; not guaranteed to be a lossless inverse of compilation.
- **Connection generation**: Identity of a single connection lifetime, isolating stale transactions, claims, and buffered reports from subsequent reconnects.
- **Inventory generation**: Identity of a single inventory run, isolating stale sessions and report consumers from successors.

## CLIs & Interactive Console

- **Reader Console (`llrp`)**: The Rust-based interactive terminal client (`src/LlrpCli.Tui/`) paired with its private self-contained .NET NDJSON IPC Host (`src/LlrpCli.Host/`); V3.0.x targets Windows x64 only.
- **C# CLI (`LlrpCli`)**: The separate cross-platform .NET command-line client (`src/LlrpCli/`) for scripted online operations and offline protocol inspection/encoding.
- **Interactive session**: One user's terminal interaction lifecycle with at most one active Reader connection; distinct from the underlying connection lifetime.
- **One-shot command**: A non-interactive CLI invocation executing a single explicit operation and exiting (for scripts and automation).
- **SIM mode (`--sim`)**: Local UI rehearsal mode in Reader Console for testing navigation and reports; never opens a network socket or contacts a reader.
- **Dashboard / Monitor view**: Live or captured read-only presentation of tags, overview, and bounded wire diagnostics (`/diagnostics`); visibility or focus never confers resource lifecycle authority.
- **Command draft / Configuration draft**: Locally edited, unsubmitted command or configuration intent; distinct from an executed operation, observed device state, or confirmed device write.
- **Interactive entrypoint**: A command or shortcut that opens an assisted workflow rather than immediately dispatching a request; assisted and text commands share the same underlying business operations.
