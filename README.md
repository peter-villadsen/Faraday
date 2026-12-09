# Faraday

**A personal memory that is a graph.** Say or type what happened ("Yesterday Jim recommended Neo4j Aura"), and
Faraday turns it into people, organizations, places, events and things, connected by what links them. Your
knowledge graph lives on your phone, in [relate](https://github.com/relatedb/relate), an embedded Cypher graph
database. [Neo4j Agent Memory (NAMS)](https://neo4j.com/labs/agent-memory/) does the extraction and keeps your
long-term memory. Ask "What did Jim recommend?" and Faraday answers from the graph, showing the facts it used.

A .NET 10 MAUI app for Android (primary) and Windows.

## How it works

```
 speak / type ──► Memory (Pending) ──► NAMS: add message ──► NAMS extracts, resolves, deduplicates
                  in the local graph       (conversation)         │  (async; poll extraction-status)
                        ▲                                          ▼
                        └──── mirror entities + relationships ◄── read back the entities the message
                              into relate (MERGE, idempotent)      mentions, with their relationships
```

* **Local-first.** A memory is written to the device graph before anything else happens, so capturing works
  offline. The graph is the outbox: a background processor works through Pending memories, leaves them Pending
  when the network or NAMS is unavailable (retrying with back-off, and again when connectivity returns), and
  marks them Failed, with the reason and a Retry button, when the problem won't fix itself.
* **NAMS does the extraction.** Each memory becomes a `user` message in one NAMS conversation. Faraday waits
  for NAMS's extraction to finish, then reads back the entities whose history mentions that message, plus
  their relationships, and merges them into relate by NAMS id. Questions also use NAMS's semantic search over
  past messages.
* **OpenAI stand-in.** Until a NAMS key is entered, extraction is a single structured-output call to OpenAI,
  merging entities on type and name. Entering a NAMS key switches over at once.
* **Answers** come from OpenAI (through `Microsoft.Extensions.AI`), using only the facts around the entities
  the question names (plus NAMS recall), and listing the facts used. The Ask tab draws them as a graph.

### The local graph

```cypher
(:Memory {id, text, created, status, error, engine, externalId})
  -[:MENTIONS]->(:Entity:Person|Organization|Location|Event|Object {id, key, name, type, description})
(:Entity)-[:RECOMMENDED|WORKS_AT|… {id, created, memoryId, predicate, confidence, when}]->(:Entity)
```

Entity types follow NAMS's POLE+O classification. Relationship types are normalised to `UPPER_SNAKE_CASE`
before they go into Cypher.

## Projects

| Project | Contents |
|---|---|
| `src/Faraday.Core` | Domain model (memories, entities, facts, graph snapshots), interfaces, settings |
| `src/Faraday.Infrastructure` | `RelateKnowledgeStore` (relate via Relate.Net), `NamsClient` + `NamsKnowledgeExtractor`, the OpenAI extractor and `GraphAnswerService`, `MemoryProcessor` (the outbox), DI registration |
| `src/Faraday.App` | MAUI app: MVVM (CommunityToolkit.Mvvm), pages Remember / Graph / Ask / Settings, speech input (CommunityToolkit.Maui), the graph canvas from Pocket Graph |
| `tests/Faraday.Tests` | xUnit tests: the store against a real in-memory relate database, the NAMS extractor against a fake NAMS, the processor |

## Build and run

Requirements: .NET 10 SDK with the `maui-android` / `maui-windows` workloads.

```powershell
dotnet test tests/Faraday.Tests                                         # 30 tests
dotnet build src/Faraday.App -f net10.0-windows10.0.19041.0 -t:Run      # Windows (opens phone-sized; --desktop for a normal window)
dotnet build src/Faraday.App -f net10.0-android -t:Run                  # Android device or emulator
```

**relate on Android.** Relate.Net has no Android native library, so `src/Faraday.App/native/android/` carries
`librelate_ffi.so` for arm64-v8a and x86_64, built with the Android NDK for the Pocket Graph hackathon
(see the README there for how to rebuild it). The csproj packs those and drops the glibc build from the package.

## Keys

| Key | Where it comes from (first match wins) |
|---|---|
| OpenAI | Settings tab → `OpenAIBearerToken` environment variable → baked into **Debug** builds from that variable |
| NAMS (`nams_…`) | Settings tab → `NEO4J_NAMS_KEY` (or `NAMS_API_KEY`) environment variable → baked into **Debug** builds from that variable |

Keys entered in Settings are kept in SecureStorage. Debug builds embed your environment's keys (in a generated
file under `obj/`, never committed) so a phone build works without typing a key: **don't give a Debug APK to
anyone**. Release builds contain no keys.

Get a NAMS workspace key from the dashboard at <https://memory.neo4jlabs.com>.

Live tests against OpenAI are opt-in: set `FARADAY_LIVE_TESTS=1` as well as `OpenAIBearerToken`.

## Live tests

`FARADAY_LIVE_TESTS=1 dotnet test --filter Category=Live` runs the tests that call real services:
`LiveNamsTests` (needs `NEO4J_NAMS_KEY`; writes a message into that NAMS workspace) and `LiveOpenAITests`
(needs `OpenAIBearerToken`). The NAMS round trip, from message to extraction to mirrored local facts, has been checked against the real service.

## Not verified yet

* **OpenAI end to end.** The live test is written, but the account in use was out of credit when it ran.
* **Speech recognition on a device.**

## License

MIT, see [LICENSE](LICENSE). The bundled relate native libraries under `src/Faraday.App/native/android` are
Apache 2.0, see [LICENSE-relate](src/Faraday.App/native/android/LICENSE-relate).
