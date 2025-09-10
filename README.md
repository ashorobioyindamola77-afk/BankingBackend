# Banking Backend (.NET 8, CQRS, MySQL, Redis, Serilog, Identity, Paystack)

A robust banking backend that implements the PDF spec:
- Account creation & details, balances, transaction history
- Deposits, withdrawals, transfers
- Monthly statements
- CQRS + clean architecture (Domain, Application, Infrastructure, API)
- MySQL persistence (EF Core), encrypted sensitive data
- RBAC via ASP.NET Core Identity
- Redis caching for hot reads
- External payment integration (Paystack) — optional bonus
- Structured logging with Serilog + request logging
- xUnit unit tests
- Swagger/OpenAPI and full setup docs

## Quick Start

### Prerequisites
- .NET 8 SDK
- Docker (for MySQL, Redis, Seq)
- Paystack test account (for bonus integration)

### 1) Start Infra via Docker
```bash
docker compose up -d
```
This starts:
- MySQL on `localhost:3307` (user: `bankuser` / password: `bankpass` / database: `bankdb`)
- Redis on `localhost:6379`
- Seq (Serilog sink) on `localhost:5341`

### 2) Configure App Settings
Create `src/Api/appsettings.Development.json`:
```json
{
  "ConnectionStrings": {
    "Default": "Server=localhost;Port=3307;Database=bankdb;User=bankuser;Password=bankpass;TreatTinyAsBoolean=false;"
  },
  "Jwt": {
    "Key": "REPLACE_WITH_LONG_RANDOM_KEY",
    "Issuer": "Banking.Api",
    "Audience": "Banking.Client"
  },
  "Encryption": {
    "Key": "REPLACE_WITH_32BYTE_BASE64_KEY" 
  },
  "Redis": {
    "Configuration": "localhost:6379"
  },
  "Paystack": {
    "SecretKey": "sk_test_xxx",
    "BaseUrl": "https://api.paystack.co"
  },
  "Serilog": {
    "Using": [ "Serilog.Sinks.Console", "Serilog.Sinks.Seq" ],
    "MinimumLevel": "Information",
    "WriteTo": [
      { "Name": "Console" },
      { "Name": "Seq", "Args": { "serverUrl": "http://localhost:5341" } }
    ]
  }
}
```

> For `Encryption.Key`, generate a 32-byte key and base64 it. Example in PowerShell:
> ```powershell
> $key = [Convert]::ToBase64String((1..32 | ForEach-Object {Get-Random -Maximum 256}))
> $key
> ```

### 3) Restore, Migrate, Run
```bash
dotnet restore
dotnet build
dotnet ef migrations add Initial --project src/Infrastructure --startup-project src/Api
dotnet ef database update --project src/Infrastructure --startup-project src/Api
dotnet run --project src/Api
```
Swagger: http://localhost:5059/swagger

### 4) Seed Roles (Admin, Teller, Customer)
Run the API once; a startup initializer seeds roles and an admin user:
- Admin: `admin@bank.local` / `Admin@12345`

### 5) Run Tests
```bash
dotnet test
```

## API Overview

See Swagger for full details. Key endpoints:

- `POST /api/auth/register` (RBAC: open) — register a customer
- `POST /api/auth/login` — obtain JWT
- `POST /api/accounts` (Admin/Teller) — create account
- `GET /api/accounts/{id}` (Owner/Admin/Teller) — details + current balance (Redis cached)
- `GET /api/accounts/{id}/transactions` — history
- `POST /api/transactions/deposit` — deposit
- `POST /api/transactions/withdraw` — withdraw
- `POST /api/transactions/transfer` — transfer
- `GET /api/statements/monthly?accountId=&year=&month=` — monthly statement

For Paystack (bonus):
- `POST /api/payments/deposit` — initialize Paystack payment and finalize deposit on webhook
- `POST /api/payments/webhook` — handles Paystack events

## Security
- RBAC with ASP.NET Core Identity + roles
- JWT auth with role checks
- Sensitive data encryption via AES (EF Core value converter)
- Validation and overdraft prevention
- Transactional consistency with EF Core + database transaction

## Structure
```
BankingBackend
├─ docker-compose.yml
├─ src
│  ├─ Domain
│  ├─ Application
│  ├─ Infrastructure
│  └─ Api
└─ tests
   └─ UnitTests
```

## Database Schema
See `docs/schema.sql` — EF migrations will generate equivalent schema.

## Notes
- This is production-leaning but simplified to fit in an exercise. You can expand resiliency, add background workers, and refine domain invariants as needed.
