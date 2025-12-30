\# SLA Management System



This repository contains a .NET-based SLA Management system designed to define, manage, calculate, and operationalize Service Level Agreements (SLAs) across services, vendors, and SBUs.



The system supports SLA modeling, KPI tracking, SLA-driven billing, document generation (PDF), and reporting, with a clear separation between domain, infrastructure, and API layers.



---



\## Core Capabilities



\- SLA definition and lifecycle management

\- KPI library and SLA-to-KPI association

\- SLA performance calculation

\- SLA-driven billing and invoicing

\- PDF generation for SLA documents and invoices

\- File management and attachments

\- Role-aware and SBU-aware access control

\- Reporting and dashboard APIs



---



\## Solution Structure



SLAMgmt

│ SLAMgmt.sln

│

├─ SLAMgmt.API

│ ├─ Controllers // API endpoints

│ ├─ Dtos // Request/response contracts

│ ├─ Infrastructure // Middleware, converters, context

│ ├─ Services // Initialization and helpers

│ ├─ wwwroot // Static frontend assets

│ └─ Program.cs // Application bootstrap

│

├─ SLAMgmt.Domain

│ ├─ SLA, KPI, Billing entities

│ └─ Core business models

│

├─ SLAMgmt.Infrastructure

│ ├─ EF Core DbContext \& migrations

│ ├─ Persistence

│ └─ Cross-cutting services

│

└─ docs // Technical documentation





---



\## Key Domains



\- \*\*SLA \& KPI Management\*\*

\- \*\*Billing \& Invoicing\*\*

\- \*\*PDF Generation\*\*

\- \*\*Security \& Context\*\*

\- \*\*Reporting \& Dashboards\*\*



---



\## Technology Stack



\- ASP.NET Core Web API

\- Entity Framework Core

\- SQL Server

\- Static HTML / JavaScript frontend

\- PDF generation via server-side services

\- Excel import/export support



---



\## Documentation



Detailed technical documentation is maintained under the `/docs` folder:

\- Architecture overview

\- SLA engine and calculation logic

\- Billing rules

\- PDF generation flow

\- Security and context model



---



\## Notes



This repository is intended to evolve as a governed SLA platform. Business rules are encoded explicitly in domain models and services, not hardcoded in the UI.



