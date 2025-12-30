\# Security and Context Model



Security in the SLA Management system is context-aware.



\## Authentication

\- Handled centrally

\- User identity is resolved early in the pipeline



\## Authorization

\- Role-based

\- SBU-aware

\- Enforced at API and service level



---



\## Current Context



A `CurrentContext` abstraction provides:

\- User identity

\- Roles

\- SBU scope



This context is injected and consumed by services to ensure consistent enforcement.



---



\## Design Principle



Security rules are enforced server-side and are not dependent on frontend behavior.



