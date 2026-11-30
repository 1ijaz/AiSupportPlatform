# Learning Notes

Short, practical notes. Each concept is expanded in the chunk where we implement it.

---

## Part A: AI Concepts Map (what we'll learn, and where)

| Concept | One-line meaning | Implemented in |
|---|---|---|
| **LLM** | A model that predicts the next token, given previous tokens | Phase 4 |
| **Token** | A piece of a word (~¾ of a word in English). Models read/write tokens, limits are counted in tokens | Phase 4 |
| **Context window** | Max tokens the model can "see" at once (prompt + history + answer) | Phase 4, 8 |
| **System prompt** | Hidden instructions that set the assistant's role and rules | Phase 4 |
| **Streaming** | Sending tokens to the UI as they're generated instead of waiting | Phase 4 |
| **Embedding** | Text turned into a list of numbers; similar meaning means nearby vectors | Phase 6 |
| **Chunking** | Splitting documents into small pieces so retrieval is precise and fits the context window | Phase 6 |
| **Vector database** | A DB optimised for "find the vectors closest to this one" | Phase 6 |
| **RAG** | Retrieve relevant chunks first, then ask the LLM to answer *using them* | Phase 7 |
| **Hallucination** | The model confidently inventing facts. RAG + strict prompts reduce it | Phase 7 |
| **Prompt injection** | Malicious text (from a user or a document) trying to override instructions | Phase 7, 12 |
| **Function calling** | The model *asks* the app to run a named function with JSON args; the app decides and executes | Phase 9 |
| **Agent** | An LLM in a loop: reason, call tools, observe results, repeat until the goal is done | Phase 10 |
| **Human-in-the-loop** | Pause an agent's sensitive action until a human approves | Phase 10 |

### Real-world analogy for the whole system
The LLM is a **smart new support employee who knows nothing about your company**.
- *System prompt* = their job description and rules.
- *RAG* = before answering, they look up the company handbook (Qdrant) and read the relevant pages.
- *Function calling* = they can use internal tools (order lookup) but only through approved screens (backend validation).
- *Agent* = they can handle a multi-step case on their own, but must get a manager's sign-off for refunds (human approval).

---

## Part B: Architectural Decisions (and the reasoning)

1. **Depend on abstractions, not Ollama.** All code uses `IChatClient` / `IEmbeddingGenerator` from
   Microsoft.Extensions.AI. Only one registration file knows we use Ollama. *Interview point:* this is the
   same idea as `ILogger`: a vendor-neutral interface with swappable implementations, plus middleware-style
   decorators (logging, caching, function invocation) wrapped around the client.
2. **Two databases, two jobs.** PostgreSQL = source of truth (documents, chats, users). Qdrant = a
   *search index* of vectors that can be rebuilt from PostgreSQL + files at any time.
3. **Tenant isolation in two places.** EF Core global query filters (relational data) **and** a mandatory
   `business_id` filter on every Qdrant search (vector data). Forgetting the second one is a classic RAG data leak.
4. **Background processing.** Embedding a 50-page PDF on a laptop CPU can take minutes, so it runs as a Hangfire job
   while the UI polls the document status.
5. **Single backend project.** Feature folders instead of multi-project clean architecture, to keep focus on AI concepts.

---

## Part C: Hardware Notes (this machine)

- CPU: Intel i7-10510U (4 cores / 8 threads, laptop, 2019), **no discrete GPU**, so Ollama runs on CPU.
- RAM: 32 GB: plenty to *load* 3B–8B models; the CPU is the bottleneck, not memory.
- Expected speed (rough): ~3B model ≈ 8–15 tokens/s; ~7–8B model ≈ 3–6 tokens/s. We'll measure in Chunk 4.2.
- **Disk:** C: has only ~10 GB free, so model files (`OLLAMA_MODELS`) and Qdrant data go on **D:**.

---

## Part D: Technical Explanations by Chunk

### Chunk 1.1: Solution setup
- **Two-phase startup.** `builder.Services.Add...` *registers* services in the DI container (nothing runs yet);
  `app.Use.../Map...` builds the **middleware pipeline**, the ordered chain each request flows through.
  Order matters: e.g. authentication must run before authorization, and both run before controllers.
- **Why the AI stack cares about DI:** later we register `IChatClient` once in `Program.cs`, and every
  service just asks for `IChatClient`. Switching Ollama → another provider touches only that registration.
- **Health checks** (`AddHealthChecks` / `MapHealthChecks`) return 200 "Healthy" or 503 "Unhealthy".
  We'll add checks for PostgreSQL, Qdrant and Ollama, which is useful because local AI models are often "not running".
- **OpenAPI + Scalar.** .NET 9+ generates the OpenAPI document natively (`Microsoft.AspNetCore.OpenApi`);
  Swashbuckle is no longer in the template. Scalar is just a UI over that JSON. Dev-only.
- **`.slnx`** is the new XML solution format (default in .NET 10): human-readable and merge-friendly, unlike `.sln`.
- **Feature folders.** A feature's controller, DTOs and service live together (`Features/Diagnostics/`).
- **DTOs** (`record SystemInfoResponse`) define exactly what leaves the API. This matters a lot later: an
  assistant's *system prompt* must never accidentally be serialized to the public chat client.

---

## Part E: Interview Notes

- *"What's the difference between middleware and a service?"* A service is an object DI creates and injects;
  middleware is a step in the request pipeline. Middleware can *use* services.
- *"Liveness vs readiness?"* Liveness = the process is alive. Readiness = its dependencies (DB, AI model) are
  available, so it can actually serve traffic. Our `/health` will grow into a readiness check.
- *"Why not return EF entities from controllers?"* Over-posting/over-exposure risk, tight coupling of API contract
  to DB schema, and circular-reference serialization issues. Use DTOs.
