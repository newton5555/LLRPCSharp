# LLRPCSharp domain glossary

Status: V3.0.0 released domain vocabulary. English is authoritative; the [public API guide](docs/guides/v3-public-api.md) defines the released behavior.

- **Reader**: one SDK facade for a connected physical or virtual LLRP endpoint. One reader uses one logical connection/session at a time.
- **Reader configuration**: device-level writable settings; distinct from read-only device status and inventory definitions.
- **Inventory intent**: version-independent description of the desired inventory behavior; not a device observation.
- **Inventory plan**: version-specific protocol resource definition (ROSpec and associated AccessSpecs), compiled from intent or authored by a caller. Editing a plan does not by itself communicate with a reader.
- **Definition authority**: responsibility for choosing or editing the protocol resource definition; SDK-generated or caller-authored.
- **Lifecycle authority**: responsibility for deploying, enabling, starting, stopping and cleaning up a resource. Independent of definition authority.
- **Managed inventory**: an inventory operation whose lifecycle is controlled by the SDK, whether its definition originates from intent or a caller-edited plan.
- **Expert resource**: a protocol resource whose lifecycle is controlled by the caller.
- **Protocol access**: typed LLRP messages and exact raw frames through the same session; not a second connection or a guarantee of unlimited device resources.
- **Attachment**: observing reports for an existing resource without implicitly acquiring lifecycle authority.
- **Desired**: requested configuration/intent or plan; not proof of application.
- **Applied**: the last confirmed SDK deployment and its resource identity; may cease to be current.
- **Observed**: device facts obtained from protocol responses/events, with freshness and scope.
- **Runtime**: live operation/session state and logical authority, not a copy of the desired configuration.
- **Resource capacity**: device-supported count of persisted resources. Separate from concurrent execution capability and logical authority.
- **Authority conflict**: a proposed mutation that conflicts with an active SDK-managed resource. Resolution must be explicit; the default PreserveForeign policy preserves unclaimed resources, and ReplaceAll requires explicit destructive authorization.
- **Reconciliation**: comparison of known desired/applied/observed state. It is not synonymous with re-deployment.
- **Projection**: mapping protocol facts or reports into high-level values; not necessarily a lossless inverse of compilation.
- **Connection generation**: identity of a particular connection lifetime, preventing stale work from affecting its successor.
- **Inventory generation**: identity of a particular inventory lifetime, preventing stale sessions or report consumers from affecting successors.

See [ADR 0009](docs/adr/0009-v3-reader-control-boundaries.md) and [v3 decision map](docs/agents/v3-decision-map.md).

## Interactive CLI

- **Interactive session**: one user's command-driven terminal interaction with at most one active Reader connection; distinct from the lifetime of that connection.
- **One-shot command**: a non-interactive CLI invocation with an explicit operation and result for scripts and automation.

- **Monitor view**: a presentation of live or captured reader observations; its visibility and keyboard focus do not confer resource lifecycle authority.
- **Command draft**: an editable, unsubmitted command; distinct from a submitted operation and from an SDK inventory intent.
- **Configuration draft**: locally edited configuration intent, distinct from observed device configuration and from a confirmed device write.
- **Interactive entrypoint**: a command that opens an assisted user workflow rather than directly submitting a fully specified operation; both entrypoints and text commands use the same business operations.
