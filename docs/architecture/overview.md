\# Architecture Overview



The SLA Management system follows a layered architecture with clear separation of concerns.



\## Layers



\### API Layer (SLAMgmt.API)

\- Exposes RESTful endpoints

\- Handles request validation and DTO mapping

\- Enforces authentication and context resolution

\- Serves static frontend assets via wwwroot



\### Domain Layer (SLAMgmt.Domain)

\- Contains core business entities:

&nbsp; - SLA

&nbsp; - KPI

&nbsp; - Invoice

&nbsp; - Clause

&nbsp; - ChangeRequest

\- Holds domain semantics without infrastructure concerns



\### Infrastructure Layer (SLAMgmt.Infrastructure)

\- Implements persistence using Entity Framework Core

\- Contains database migrations and DbContext

\- Provides cross-cutting services (email, PDF, files, logging)



---



\## Request Flow



Client → Controller → Domain / Infrastructure Services → Database  

&nbsp;                                      ↓  

&nbsp;                                    PDF / Email / Files



---



\## Cross-Cutting Concerns



\- Security context is resolved early via middleware

\- SBU scoping is enforced consistently

\- Audit and activity logging is centralized



The architecture is intentionally modular to support future separation into services if required.



