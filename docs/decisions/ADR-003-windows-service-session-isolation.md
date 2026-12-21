# ADR-003: Windows Service Session Isolation

- **Status**: Accepted
- **Context**: Windows Services run in Session 0, which cannot access the interactive user's desktop for screen capture or input injection.
- **Decision**:
  - Isolate `DroidDesk.Windows.Service` (Session 0) from interactive desktop capabilities via `ISessionBroker` in `DroidDesk.Windows.SessionAgent`.
  - Keep OS-specific APIs behind interfaces in `DroidDesk.Windows.Contracts`.
- **Consequences**: The service runs with minimal privileges while enabling a dedicated interactive session helper in Phase 3.
