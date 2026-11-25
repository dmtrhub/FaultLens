# FaultLens — AI Log & Incident Triage Engine

## 1. Pregled i cilj projekta
**FaultLens** je backend-first full-stack sistem za prijem logova i grešaka iz produkcije, kompresiju ponavljajućih grešaka („Incident Storm“), asinhronu AI trijažu pomoću vektorske pretrage i prikaz u realnom vremenu.

Sistem rešava tri konkretna problema u produkciji:
1. **Incident Storm kompresija:** Umesto kreiranja stotina duplih incidenata i skupih LLM poziva, identične greške se grupišu po fingerprint-u u vremenskom prozoru putem Redis-a, uz praćenje broja pojavljivanja (`OccurrenceCount`) i uštede AI troškova.
2. **Kontekstualna AI trijaža (Release + Living Runbook):** Sistem povezuje incident sa nedavnim `ReleaseDeployment` verzijama (detekcija regresija), pronalazi slične prošle incidente pomoću `pgvector` embedding-a i koristi **Living Runbook** (bazu potvrđenih rešenja koje su inženjeri uneli pri zatvaranju prethodnih incidenata).
3. **Otpornost i pouzdanost (Resilience):** Prijem logova (`202 Accepted`) ne zavisi od dostupnosti AI servisa. Obrada ide asinhrono preko RabbitMQ-a sa retry mehanizmom, Dead-Letter Queue (DLQ) i mogućnošću naknadnog replay-a.

---

## 2. Arhitektonski principi (Pragmatic Engineering)
- **Stil arhitekture:** Modularni monolit (Clean Architecture + CQRS preko MediatR-a) sa dva izvršna host procesa:
  1. `FaultLens.Api` (ASP.NET Core Web API + SignalR Hub)
  2. `FaultLens.Worker` (.NET BackgroundService worker za RabbitMQ potrošače i AI obradu)
- **Bez over-engineering-a:** Ne praviti 10 mikroservisa. Moduli (`Incidents`, `Releases`, `Runbooks`, `Ingestion`, `Audit`) imaju jasne granice unutar deljenog Domain/Application sloja.
- **Svaka tehnologija ima jasnu svrhu:**
  - **PostgreSQL + `pgvector`:** Source of truth za relacione entitete, audit logove, JSONB metapodatke i vektorske embedding-e (`vector`).
  - **Redis:** Kratkoročna deduplikacija (storm window), rate limiting po API ključu/korisniku i keširanje agregiranih metrika.
  - **RabbitMQ:** Asinhrono razdvajanje ingest-a od AI trijaže, kontrola konkurentnosti (`prefetch`), retry i DLQ.
  - **SignalR:** Real-time osvežavanje dashboard-a kada stigne novi incident, završi se AI analiza ili se promeni status.

---

## 3. Struktura .NET Solution-a

FaultLens.sln
├── src/
│   ├── FaultLens.Domain/          # Entiteti, Value Objects, Enum-i, Domain Events, Domain Exceptions
│   ├── FaultLens.Application/     # CQRS Commands/Queries, MediatR Handlers, FluentValidation, DTOs, Interfejsi
│   ├── FaultLens.Infrastructure/  # EF Core (PostgreSQL + pgvector), Redis, RabbitMQ, AI/Embedding klijenti, Polly, PII Redactor
│   ├── FaultLens.Api/             # REST Controllers/Endpoints, Middleware (ProblemDetails, CorrelationId), Auth, SignalR Hub
│   └── FaultLens.Worker/          # BackgroundService consumers, Retry/DLQ handler, Triage orchestrator
├── web/                           # React + TypeScript + Tailwind operativni dashboard
├── tests/
│   ├── FaultLens.UnitTests/       # Domen, fingerprint logika, validatori, structured output parseri
│   └── FaultLens.IntegrationTests/# Testcontainers (PostgreSQL + pgvector, RabbitMQ, Redis)
├── docker-compose.yml
└── .github/workflows/ci.yml

---

## 4. Domenski model i entiteti

- `ServiceSource`: `Id` (`Guid`), `Name` (`string`, unique), `Environment` (`Production`, `Staging`, `Development`), `ApiKeyHash` (`string`), `ApiKeyPrefix` (`string`), `IsActive` (`bool`), `CreatedAt` (`DateTimeOffset`).
- `ReleaseDeployment`: `Id` (`Guid`), `ServiceName` (`string`), `Environment` (`string`), `Version` (`string`), `CommitSha` (`string?`), `ChangeSummary` (`string`), `ChangedModulesJson` (`string?`), `DeployedAt` (`DateTimeOffset`).
- `Incident`: `Id` (`Guid`), `Fingerprint` (`string`, indexed), `ServiceName` (`string`), `Environment` (`string`), `ReleaseVersion` (`string?`), `ExceptionType` (`string`), `Message` (`string`), `StackTrace` (`string`), `RawMetadataJson` (`string?`), `Severity` (`Low`, `Medium`, `High`, `Critical`), `Status` (`New`, `Triaging`, `Triaged`, `NeedsManualTriage`, `Resolved`, `Ignored`), `OccurrenceCount` (`int`), `FirstSeenAt` (`DateTimeOffset`), `LastSeenAt` (`DateTimeOffset`), `ResolvedAt` (`DateTimeOffset?`).
- `IncidentAnalysis`: `Id` (`Guid`), `IncidentId` (`Guid`, FK), `RootCauseHypothesis` (`string`), `SuspectedComponent` (`string`), `RecommendedAction` (`string`), `DeploymentCorrelationNote` (`string?`), `ConfidenceScore` (`double`), `ModelName` (`string`), `Embedding` (`Vector`), `CreatedAt` (`DateTimeOffset`).
- `ResolutionRunbookEntry`: `Id` (`Guid`), `IncidentId` (`Guid`, FK), `Title` (`string`), `ResolutionSummary` (`string`), `RootCauseConfirmed` (`string`), `Embedding` (`Vector`), `CreatedByUserId` (`Guid`), `CreatedAt` (`DateTimeOffset`).
- `AuditLog`: `Id` (`Guid`), `ActorType` (`User`, `System`, `ServiceApiKey`), `ActorId` (`string`), `Action` (`string`), `EntityType` (`string`), `EntityId` (`string`), `DetailsJson` (`string?`), `CreatedAt` (`DateTimeOffset`).

---

## 5. Ključni poslovni tokovi

### Tok 1: Log Ingest & Incident Storm kompresija
1. Klijentski servis šalje `POST /api/v1/ingest/logs` sa `X-Api-Key` zaglavljem.
2. `FluentValidation` validira obavezna polja i veličinu payload-a.
3. `SensitiveDataRedactor` maskira osetljive obrasce (`Bearer` tokeni, lozinke, API ključevi, konekcioni stringovi) pre upisa u bazu ili slanja ka AI-ju.
4. `FingerprintGenerator` računa deterministički SHA-256 hash na osnovu `ServiceName + Environment + ExceptionType + NormalizedTopFrames`.
5. Provera u Redis-u (`storm:{fingerprint}` sa TTL npr. 5 minuta):
   - Ako postoji aktivan incident: Atomarno uvećava `OccurrenceCount` i `LastSeenAt` u PostgreSQL-u, uvećava brojač ušteđenih AI poziva u Redis-u i šalje lakši SignalR događaj (`IncidentOccurrenceUpdated`). Vraća `202 Accepted`.
   - Ako je nov incident: Kreira `Incident` sa statusom `New`, postavlja ključ u Redis, publikuje `IncidentCreatedIntegrationEvent` u RabbitMQ i vraća `202 Accepted`.

### Tok 2: Asinhrona AI trijaža (`TriageWorker`)
1. Worker prima poruku iz `incidents.triage.queue` (uz manual `BasicAck` / `BasicNack`).
2. Idempotentnost: Proverava da li za `IncidentId` već postoji `IncidentAnalysis`. Ako postoji, potvrđuje poruku (`Ack`) i završava.
3. Ažurira status u `Triaging`.
4. Dohvata poslednji `ReleaseDeployment` za dati `ServiceName` i `Environment` (npr. u poslednjih 24h) radi provere regresije.
5. Generiše embedding za normalizovani opis greške + stack trace.
6. Pretražuje `pgvector` (cosine distance):
   - Top 3 najsličnija prethodna incidenta.
   - Top 3 najsličnija zapisa iz `ResolutionRunbookEntry`.
7. Poziva LLM servis koristeći Structured Output (strict JSON schema) sa kontekstom greške, nedavnog deploy-a i pronađenih sličnih slučajeva.
8. Validira JSON odgovor. Upisuje `IncidentAnalysis`, menja status incidenta u `Triaged`, upisuje `AuditLog` i emituje `IncidentTriaged` događaj preko SignalR-a.

### Tok 3: Living Runbook (Closed-Loop učenje)
1. Inženjer na dashboard-u zatvara incident (`PATCH /api/v1/incidents/{id}/resolve`) i unosi `Title`, `RootCauseConfirmed` i `ResolutionSummary`.
2. Sistem generiše embedding za potvrđeno rešenje i čuva ga u `ResolutionRunbookEntry`.
3. Pri budućim sličnim greškama, AI automatski koristi ovo dokazano rešenje u analizi.

### Tok 4: Retry, Dead-Letter Queue (DLQ) i Replay
- Pozivi ka AI i Embedding provajderima zaštićeni su preko `Polly` (timeout + exponential backoff retry + circuit breaker).
- Ako obrada poruke ne uspe nakon maksimalnog broja pokušaja (npr. 3):
  - Poruka se prebacuje u `incidents.triage.dlq`.
  - Incident dobija status `NeedsManualTriage` sa zabeleženim razlogom greške.
- Admin putem `POST /api/v1/admin/dlq/replay` može ponovo da ubaci poruke iz DLQ-a u glavni red kada se AI servis oporavi.

---

## 6. Bezbednost, Exception Handling i Standardi Koda
- **Serilog:** Strukturisano logovanje u svim slojevima sa `CorrelationId`, `IncidentId` i `ServiceName` propertijima.
- **Global Exception Handling:** Centralizovani `IExceptionHandler` u ASP.NET Core-u koji sve izuzetke mapira na standardni RFC 7807 `ProblemDetails`. Nikada ne izlagati sirove stack trace-ove klijentu u produkciji.
- **Autentifikacija i autorizacija:**
  - Dashboard korisnici: JWT Bearer + RBAC role (`Admin`, `Engineer`, `Viewer`).
  - Ingest servisi: `X-Api-Key` autentifikacija; u bazi čuvati isključivo SHA-256/HMAC hash ključa.
- **Konfiguracija:** Svi kredencijali i tajne dolaze iz environment varijabli / User Secrets. Bez hardkodovanih tajni.
- **Testabilnost:** Svi spoljni servisi (AI klijent, Embedding klijent, Clock, MessagePublisher, SignalR notifier) moraju biti iza jasnih interfejsa u `Application` sloju.

---

## 7. Demo i Chaos kontrole (za prezentaciju)
Implementirati jasno izolovan `/api/v1/demo` kontroler (zaštićen rolom ili konfiguracionim flag-om `EnableDemoEndpoints`):
- `POST /api/v1/demo/simulate-storm`: Kreira simulirani `ReleaseDeployment` i šalje mešavinu novih i ponovljenih grešaka kroz stvarni ingest tok.
- `POST /api/v1/demo/chaos/ai-outage`: Privremeno uključuje/isključuje simulirani pad AI servisa kako bi se uživo demonstrirali retry mehanizam, punjenje DLQ-a, prelazak u `NeedsManualTriage` i naknadni DLQ Replay.

---

## 8. Plan implementacije po fazama
- **Faza 1 (Core & Infrastruktura):** Solution struktura, `docker-compose.yml` (PostgreSQL + pgvector, Redis, RabbitMQ), EF Core entiteti i migracije, Serilog, globalni `ProblemDetails` handler, osnovni Auth (JWT + API Key).
- **Faza 2 (Ingestion & Redis Storm Compression):** `POST /api/v1/ingest/logs`, PII redaction, fingerprint generator, Redis storm deduplikacija, `ReleaseDeployment` endpointi i unit testovi.
- **Faza 3 (RabbitMQ & TriageWorker + AI/pgvector):** RabbitMQ exchange/queue/retry/DLQ konfiguracija, `TriageWorker`, Embedding + `pgvector` pretraga, LLM Structured Output sa Polly politikama i DLQ Replay.
- **Faza 4 (Living Runbook & SignalR):** Zatvaranje incidenata sa unosom rešenja, vektorizacija runbook-a, SignalR real-time hub i integracioni testovi (`Testcontainers`).
- **Faza 5 (React + TypeScript Dashboard & CI/CD):** UI za live incidente, detalje analize, slične incidente/runbook, releases, demo/chaos kontrole, GitHub Actions CI i deployment.