# How to Run the AI Customer Support Platform

This guide takes you from a fresh clone to a running app on a **Windows** machine. Then it shows how to try every feature.
The first setup takes about 30–60 minutes, most of it downloads. After that, starting the app is one command.

- [1. What you are going to run](#1-what-you-are-going-to-run)
- [2. Install the prerequisites](#2-install-the-prerequisites)
- [3. One-time setup](#3-one-time-setup)
- [4. Start the app (every day)](#4-start-the-app-every-day)
- [5. Try it out: a guided tour](#5-try-it-out-a-guided-tour)
- [6. Stop the app](#6-stop-the-app)
- [7. Run the tests](#7-run-the-tests)
- [8. Troubleshooting](#8-troubleshooting)
- [9. Reference: ports, URLs and settings](#9-reference-ports-urls-and-settings)

---

## 1. What you are going to run

| Part | What it does | Runs as | Port |
|---|---|---|---|
| **PostgreSQL 18** | Main database: businesses, users, assistants, conversations, background jobs | Windows service | 5435 |
| **Qdrant** | Vector database for the knowledge base (document chunks as embeddings) | Docker container | 6333, 6334 |
| **SearXNG** | Free metasearch engine for the assistants' live web search (Phase 13); optional, the app works without it | Docker container | 8888 (this machine only) |
| **Ollama** | Runs the AI models locally on your CPU. No paid API, no internet needed once the models are downloaded | Background app | 11434 |
| **API** | ASP.NET Core (.NET 10) backend | `dotnet run` | 5080 |
| **Frontend** | React app served by the Vite dev server | `npm run dev` | 5173 |

You open the frontend at http://localhost:5173. In development it forwards `/api/*` calls to the API, so you never need to
call the API directly.

**Hardware:** 16 GB of RAM is comfortable (8 GB works, slowly). You need about 5 GB of free disk space for the models,
the Docker image and the build output. No GPU is needed. On a CPU, an AI reply takes a few seconds to start, and the
very first request loads the model, which can take up to a minute.

---

## 2. Install the prerequisites

Install these once. The versions shown are the ones the project was built with; newer minor versions are fine.

| Tool | Version | Where to get it | Check it works |
|---|---|---|---|
| Git | any recent | https://git-scm.com | `git --version` |
| .NET SDK | 10.x | https://dotnet.microsoft.com/download | `dotnet --version` |
| EF Core tools | 10.x | `dotnet tool install --global dotnet-ef` | `dotnet ef --version` |
| Node.js (with npm) | 24.x LTS or newer | https://nodejs.org | `node --version` |
| PostgreSQL | 18 | https://www.postgresql.org/download/windows/ | the service "postgresql-x64-18" is running |
| Docker Desktop | any recent | https://www.docker.com/products/docker-desktop | `docker info` |
| Ollama | any recent | https://ollama.com/download | http://localhost:11434/api/version |

**PostgreSQL install notes:**
- The project uses **port 5435**. You can pick 5435 in the installer, or keep the default 5432 and pass `-Port 5432` in
  step 3.2. Step 3.2 then writes the matching connection string for you. Only `scripts/dev.ps1` checks 5435 by name; see
  the troubleshooting section.
- Remember the password you give the `postgres` superuser. Step 3.2 asks for it once.

**Ollama install note:** models are stored in `C:\Users\<you>\.ollama` by default. If drive C: is short on space, set the
`OLLAMA_MODELS` user environment variable to a folder on another drive **before** pulling models, then restart Ollama:

```powershell
[Environment]::SetEnvironmentVariable('OLLAMA_MODELS', 'D:\Ollama\models', 'User')
```

---

## 3. One-time setup

Run all commands in **PowerShell**, from the repository folder unless a step says otherwise.

### 3.1 Get the code

```powershell
git clone https://github.com/1ijaz/AiSupportPlatform.git
cd AiSupportPlatform
```

### 3.2 Create the database and store its connection string

```powershell
powershell -ExecutionPolicy Bypass -File infra\postgres\setup-database.ps1
# PostgreSQL on another port, or psql somewhere else?
#   ... setup-database.ps1 -Port 5432 -PsqlPath "C:\Program Files\PostgreSQL\18\bin\psql.exe"
```

The script:
1. creates the `aisupport` database and its own login role, `aisupport_app`, with a random password;
2. asks you for the `postgres` superuser password once;
3. saves the connection string in **.NET user-secrets**, which live in your user profile, outside the repository.

The generated password is never printed. You can safely run the script again; it then sets a new password.

### 3.3 Create the JWT signing key

The API signs login tokens with this key and refuses to start without one:

```powershell
cd backend\src\AiSupport.Api
$b = New-Object byte[] 64; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
dotnet user-secrets set "Jwt:SigningKey" ([Convert]::ToBase64String($b))
cd ..\..\..
```

### 3.4 Choose where uploaded documents are stored

In development the API stores uploads in the folder set by `Storage:RootPath`. Its default in
`appsettings.Development.json` is `D:\Projects\AiSupportPlatform\.data\uploads`. **If your clone is somewhere else, or you
have no D: drive**, point it at your own folder. The folder is created automatically:

```powershell
cd backend\src\AiSupport.Api
dotnet user-secrets set "Storage:RootPath" "$((Resolve-Path ..\..\..).Path)\.data\uploads"
cd ..\..\..
```

The `.data` folder is git-ignored.

### 3.5 Create the database tables

```powershell
cd backend\src\AiSupport.Api
dotnet ef database update
cd ..\..\..
```

Run this again whenever you pull changes that add migrations. You can also pass `-Migrate` to the start script in step 4.

### 3.6 Download the AI models

With Ollama running, download the chat model and the embedding model:

```powershell
ollama pull qwen3.5:2b-q4_K_M     # chat model (Ai:ChatModel)
ollama pull nomic-embed-text      # embedding model, about 274 MB (Ai:EmbeddingModel)
ollama run qwen3.5:2b-q4_K_M "Say hello in one sentence."   # quick test; first run loads the model
```

On a slow connection, start the downloads early. `ollama pull` resumes if it's interrupted.

### 3.7 Install the frontend packages

```powershell
cd frontend
npm install
cd ..
```

The start script also does this automatically on first run if `node_modules` is missing.

### 3.8 Check everything

```powershell
powershell -ExecutionPolicy Bypass -File scripts\dev.ps1 -CheckOnly
```

Every line should say `OK`, followed by "Everything the app needs is ready." Otherwise the script lists what to fix.
Qdrant doesn't need a setup step of its own: the start script runs `docker compose up -d` for you, and the API creates
its collection on first start.

---

## 4. Start the app (every day)

### The one-command way (recommended)

```powershell
powershell -ExecutionPolicy Bypass -File scripts\dev.ps1
```

The script:
1. checks PostgreSQL, Docker, Qdrant, SearXNG, Ollama, the two models and your user-secrets (it never prints secret values);
2. starts Qdrant and SearXNG (`docker compose up -d`) and Ollama if they aren't running;
3. starts the **API** in its own window and waits until it answers;
4. starts the **frontend** in its own window;
5. opens http://localhost:5173 in your browser.

Anything that is already running is left alone, so it's safe to run the script twice.

| Option | Effect |
|---|---|
| `-CheckOnly` | Only check; start nothing |
| `-Migrate` | Apply new database migrations before starting the API |
| `-NoFrontend` | Start only the API |
| `-NoBrowser` | Don't open the browser |

### The manual way

Use this if you prefer separate terminals, or to see exactly what happens:

```powershell
# 1. Qdrant + SearXNG
docker compose up -d

# 2. Ollama: start "Ollama" from the Start menu (or run: ollama serve)

# 3. API (terminal 1)
cd backend
dotnet run --project src/AiSupport.Api --launch-profile http

# 4. Frontend (terminal 2)
cd frontend
npm run dev
```

Then open http://localhost:5173.

### Is it healthy?

Open http://localhost:5080/health. It shows the status of each dependency:
- **Healthy:** everything works.
- **Degraded:** the app runs, but something is missing, usually Ollama or a model. The response names it.
- **Unhealthy (HTTP 503):** PostgreSQL or Qdrant can't be reached.

---

## 5. Try it out: a guided tour

The repository includes a sample knowledge base for a fictional shoe shop, "Stride Shoes", in `samples/knowledge-base/`.
Follow these steps in order. Each one builds on the previous one.

1. **Register.** At http://localhost:5173 click **Register**, then enter a business name, your email and a password. You are
   signed in as the owner of a new business. Each business sees only its own data.
2. **Create an assistant.** Open **Assistants**, then **New assistant**:
   - give it a name, a welcome message and instructions (for example: "You help customers of Stride Shoes. Be friendly
     and brief.");
   - tick **Active**;
   - optionally tick **Can create support tickets** and **Can request refunds**.
3. **Upload knowledge.** Open the assistant, then **Knowledge base**. Upload the `.txt`, `.pdf` or `.docx` files from
   `samples/knowledge-base/` (each file can be up to 10 MB).
   - Each file goes Queued → Processing → **Ready**. That takes about 10 seconds for a small document on a CPU.
   - **Test search** shows which passages match a question, with similarity scores.
4. **Load store data.** Open **Store data**, then **Load sample data**. This adds products and six orders, which the
   assistant looks up with *tools*.
5. **Test in the playground.** On the assistant page, click **Test in playground** and try:
   - "What is your return policy?" The answer comes from the documents, with citations like [1].
   - "How much are the Trail Runner 2 shoes?" The assistant uses the product lookup tool.
   - "Where is my order SS-10421? My email is alex.morgan@example.com" It uses the order lookup tool. Both the order
     number and the email must match.
6. **Chat as a customer.** On the assistant page, click **Open customer chat**. This public page works without signing in;
   share its link with customers. Try:
   - "My shoes from order SS-10421 arrived torn, I want to talk to a person." If tickets are enabled, the assistant
     creates a support ticket (reference `T-…`) and the conversation becomes Escalated.
   - "I want a refund for order SS-10423, email sam.lee@example.com, they're too small." If refunds are enabled, the
     assistant requests a refund (reference `R-…`) and tells the customer it awaits approval.
7. **Work the queue as the business:**
   - **Approvals:** approve or reject the refund. The paused AI agent resumes and answers in the customer's chat within
     about 10 seconds, with no reload needed.
   - **Tickets:** open, in-progress and closed tickets.
   - **Conversations:** every customer chat, with the sources used and each tool call the assistant made.
8. **See the dashboard.** The **home page** shows activity for the last 7, 30 or 90 days: conversations, AI replies,
   what needs attention, activity per day and per assistant, tool usage and the state of the knowledge base.
9. **Live web search (needs SearXNG running).** In the assistant editor tick **Can search the web** and list the websites
   it may use, one per line (for example `samsung.com` and `dell.com`), then save. Ask in the customer chat: "What are the
   specs of the Dell XPS 14?" You see "Searching the web…", then an answer with a clickable link. Prices are quoted only
   when the shop publishes them as product data; otherwise the assistant says so and gives the link. On a CPU an answer
   with a web search takes about 1 minute. Good websites to start with: gsmarena.com, notebookcheck.net, dell.com,
   apple.com, samsung.com, asus.com, oneplus.com, priceoye.pk, whatmobile.com.pk (tested; hp.com, lenovo.com, acer.com,
   mi.com, bestbuy.com and others refuse automated readers).

Developer extras:
- **API explorer:** http://localhost:5080/scalar. Paste a token from `POST /api/auth/login` into the Bearer box.
- **Background jobs:** http://localhost:5080/hangfire (Development only).
- **RAG evaluation:** `node tools/evaluate-rag.mjs retrieval`. See `samples/README.md`.

---

## 6. Stop the app

| Part | How to stop it |
|---|---|
| API, frontend | Close their windows, or press **Ctrl+C** in them |
| Qdrant, SearXNG | `docker compose stop` (Qdrant's data is kept in a Docker volume) |
| Ollama | Quit it from the system tray (it uses no CPU while idle) |
| PostgreSQL | Leave it running (it's a Windows service), or stop it in *Services* |

---

## 7. Run the tests

```powershell
cd backend
dotnet test                                          # all 353 tests
dotnet test --project tests/AiSupport.UnitTests       # fast, no Docker (about 5 s)
dotnet test --project tests/AiSupport.IntegrationTests
```

- The integration tests need **Docker Desktop running**. They start their own throwaway PostgreSQL and Qdrant
  containers, so they never touch your development database, and they use a fake AI model, so Ollama isn't needed.
- **Stop the API first.** A running API locks the build output, and the build fails with "file is being used by another
  process".

Frontend checks:

```powershell
cd frontend
npm run lint        # oxlint
npm run build       # type-check + production build
```

---

## 8. Troubleshooting

| Symptom | Cause and fix |
|---|---|
| API exits at startup: "ConnectionStrings:Default" or "Jwt:SigningKey" is missing | Run steps 3.2 and 3.3. Check with `dotnet user-secrets list` in `backend\src\AiSupport.Api`. Careful: that command prints the values, so don't share its output |
| API exits at startup: "Storage:RootPath ..." or an error about the `D:\` path | Do step 3.4 |
| `dev.ps1` says PostgreSQL is not listening on 5435 | Start the service as administrator: `Start-Service postgresql-x64-18`. If your PostgreSQL uses 5432, the API still works (its connection string has your port), but `dev.ps1` checks 5435: start the app the manual way, or change `5435` in `scripts\dev.ps1` |
| `/health` shows Qdrant Unhealthy | Start Docker Desktop, then run `docker compose up -d` |
| `/health` shows Ollama Degraded, or chats say "AI service unavailable" | Start Ollama. If a model is named as missing, `ollama pull` it (step 3.6) |
| A document stays "Failed" | The reason is shown next to it. Common causes: a scanned PDF (images only, no text; OCR isn't supported), or Ollama is stopped. Fix it, then click **Retry** |
| The first AI reply takes up to a minute | Normal: Ollama is loading the model into memory. Later replies are much faster |
| "Too many requests" (HTTP 429) | Rate limits: 10 per minute per IP for login, registration and the customer chat; 20 per minute for the playground. Wait a minute |
| Account locked after failed logins | Wait 15 minutes; the lock clears by itself |
| Signed out unexpectedly | Tokens expire after 60 minutes; sign in again |
| `dotnet test` fails with "file is being used by another process" | Stop the running API first |
| `npm run dev` picks port 5174 | Something already uses 5173, probably an earlier Vite window. Close it |
| `scripts\dev.ps1` "cannot be loaded because running scripts is disabled" | Run it as shown: `powershell -ExecutionPolicy Bypass -File scripts\dev.ps1` |

---

## 9. Reference: ports, URLs and settings

| URL | What |
|---|---|
| http://localhost:5173 | The app (frontend) |
| http://localhost:5080/health | Readiness of PostgreSQL, Qdrant and Ollama |
| http://localhost:5080/health/live | Is the API process up? |
| http://localhost:5080/scalar | Interactive API explorer (Development) |
| http://localhost:5080/hangfire | Background jobs dashboard (Development, local only) |
| http://localhost:6333/dashboard | Qdrant's own dashboard |
| http://localhost:8888 | SearXNG's own search page (the API uses its JSON output) |

**Where settings come from** (later entries win): `appsettings.json` → `appsettings.Development.json` → user-secrets →
environment variables (written as `Section__Key`, for example `Ai__ChatModel`).

| Setting | Default | Purpose |
|---|---|---|
| `ConnectionStrings:Default` | (user-secrets) | PostgreSQL connection |
| `Jwt:SigningKey` | (user-secrets) | Signs login tokens (at least 32 random bytes) |
| `Storage:RootPath` | `D:\Projects\AiSupportPlatform\.data\uploads` (Development) | Folder for uploaded documents |
| `Ai:ChatModel` | `qwen3.5:2b-q4_K_M` | Ollama model used for answers |
| `Ai:EmbeddingModel` | `nomic-embed-text` | Ollama model used for embeddings |
| `Ai:OllamaEndpoint` | `http://localhost:11434` | Where Ollama runs |
| `Qdrant:Host`, `HttpPort`, `GrpcPort` | `localhost`, 6333, 6334 | Where Qdrant runs |
| `Cors:AllowedOrigins` | none | Only needed if the frontend is served from a different origin than the API |
| `RateLimiting:*` | 10 / 10 / 20 / 300 per minute | Auth, public chat, playground, all requests |

To try a different chat model, pull it with Ollama and set `Ai:ChatModel`, for example with
`dotnet user-secrets set "Ai:ChatModel" "<model>"`. Then restart the API. `node tools/benchmark-models.mjs <model> <model>`
compares speed and answer quality on your machine.

Before deploying anywhere other than your own machine, read [SECURITY.md](SECURITY.md): its checklist covers HTTPS,
secrets, CORS and the database setup.
