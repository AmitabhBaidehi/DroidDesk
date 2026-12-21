# ADR-001: Technology Stack

- **Status**: Accepted
- **Context**: DroidDesk requires a native Windows agent, a native Android client, and a self-hosted control plane.
- **Decision**:
  - **Windows & Backend**: C# / .NET 10 (Worker Service + ASP.NET Core Web API + SignalR + SQLite).
  - **Android**: Kotlin + Jetpack Compose + MVVM + Coroutines/Flow.
- **Consequences**: Strong type safety, shared .NET contracts between Windows Agent and Server, and first-class Android Keystore / Windows DPAPI support.
