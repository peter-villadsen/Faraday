# Faraday

![Faraday: your memory, as a graph](art/faraday-banner.png)

**A personal memory that is a graph.** Say or type what happened ("Yesterday Jim recommended Neo4j Aura"), and
Faraday turns it into people, organizations, places, events and things, connected by what links them. Your
knowledge graph lives on your phone, in [relate](https://github.com/relatedb/relate), an embedded Cypher graph
database. [Neo4j Agent Memory (NAMS)](https://neo4j.com/labs/agent-memory/) does the extraction and keeps your
long-term memory. Ask "What did Jim recommend?" and Faraday answers from the graph, showing the facts it used.

A .NET 10 MAUI app for Android (primary) and Windows.

**[Watch the 1:34 demo](https://youtu.be/lkF4W289Rhg).**

## Try it in five minutes

1. **Download** from the [latest release](https://github.com/peter-villadsen/Faraday/releases/latest):
   - **Windows 10/11 x64:** `Faraday-windows-x64.zip`. Unzip it and run `Faraday\Faraday.App.exe`. It is
     self-contained: no .NET or anything else to install. The app isn't code-signed, so Windows may say it
     "protected your PC": choose **More info → Run anyway**. It opens phone-sized; start it with `--desktop` for
     a normal window.
   - **Android phone (arm64) or emulator (x86_64):** `Faraday-android.apk`. Allow "install unknown apps".
2. **Enter your keys** on the **Settings** tab and tap **Save** (they take effect at once):

   | Key | Needed for | Where to get it |
   |---|---|---|
   | **OpenAI API key** (`sk-…`) | Answers (Ask), plain-language search (Graph → Find), speech on Windows. Without a NAMS key, also extraction. | <https://platform.openai.com/api-keys>; the account needs credit. |
   | **Neo4j Agent Memory key** (`nams_…`) | Extraction into the knowledge graph and long-term memory. Optional: without it, OpenAI extracts instead. | Sign in at <https://memory.neo4jlabs.com>, let it set up your free database, then create an API key. |

   On Windows you can instead set the environment variables `OpenAIBearerToken` and `NEO4J_NAMS_KEY` before
   starting the app; anything typed in Settings wins.
3. **Try it:** on **Remember**, tap **Example**, then **Remember**. After a few seconds the memory shows the
   people, places and things found in it. Tap **Example** again for more. Then:
   - **Ask:** "What did Jim recommend?"
   - **Graph:** pick an example query from the menu, tap a node and **Centre**, or **Find** "who works at Neo4j".
     The Cypher behind every view is in the editor; edit it and tap **▶ Run**.

🎤 **Speak** is optional: if the microphone doesn't work, type instead. Every button explains itself in a tooltip
(hover on Windows, press and hold on Android).

**With no keys at all** the app still runs: memories are saved (as *Pending*) and the Graph tab's Cypher works,
but nothing is extracted or answered.

**If Remember says the Neo4j Agent Memory database is unavailable:** the free database is removed after a few
days without use (a snapshot is kept). Sign in at <https://memory.neo4jlabs.com> and set the database up again,
restoring the snapshot if offered, then tap **Retry** on the memory. Or clear the Neo4j Agent Memory key under
Settings, and OpenAI extracts instead. Nothing on the device is lost either way: the memories and the local graph
stay in relate.

## Architecture

```
 Faraday.App  (MAUI, MVVM)
   Remember                 Ask                       Graph                      Settings
   CaptureViewModel         AskViewModel              GraphViewModel, GraphCanvas  SettingsService
   SpeechInput                   │                         │
        │                        │                         │
        ▼                        ▼                         ▼
 Faraday.Infrastructure
   MemoryProcessor (outbox) ──► NamsKnowledgeExtractor ───────────────────► NAMS  (REST)
        │                       OpenAIKnowledgeExtractor (no NAMS key) ───► OpenAI
        │                       GraphAnswerService (facts + NAMS recall) ─► OpenAI, NAMS
        │                       NamsGraphSync (everything NAMS knows) ────► NAMS
        │                       CypherWriter (plain words → Cypher) ──────► OpenAI
        ▼                                 │
   RelateKnowledgeStore ◄─────────────────┘
        │
        ▼
   relate graph on the device  (Relate.Net → librelate_ffi)
```

### The moving pieces

| Piece | What it does |
|---|---|
| **Remember tab** (`CaptureViewModel`, `SpeechInput`) | Takes a typed or dictated sentence (dictation: the phone's own recognizer on Android; on Windows, a recording transcribed by OpenAI, see [Speaking](#speaking)) and writes it to the local graph as a `Memory` with status *Pending*. That is all it waits for, so capture is instant and works offline. |
| **`MemoryProcessor`** | The outbox. A background loop takes Pending memories one at a time, extracts them, and writes the result. A network or NAMS outage leaves the memory Pending (retried with back-off from 5 s to 2 min, and at once when connectivity, a key or the app's foreground state changes); a problem that won't fix itself (bad key, out of credit) marks it *Failed* with the reason and a Retry button. Interrupted work is picked up again at start-up. |
| **`NamsKnowledgeExtractor`** | Sends the memory as a `user` message to Faraday's NAMS conversation, polls `extraction-status` until NAMS has extracted, resolved and deduplicated it, then reads back the entities the message touched: those updated since just before it, kept if their name occurs in the text or, for the rest, if their NAMS history mentions the message. Their relationships come from the entity details; ones NAMS rates below the confidence cut-off (Settings, default 0.7) are left out. |
| **`OpenAIKnowledgeExtractor`** | A stand-in until a NAMS key is entered: one structured-output call that returns entities and relationships. |
| **`RelateKnowledgeStore`** | The local graph in [relate](https://github.com/relatedb/relate) through Relate.Net. Writes go through one writer connection and are idempotent (`MERGE` on NAMS ids), so retrying a memory never duplicates anything; reads use a second connection. Labels and relationship types can't be Cypher parameters, so they are normalised (POLE+O labels, `UPPER_SNAKE_CASE` types) before they are written into a query. |
| **`NamsGraphSync`** | Pulls every entity NAMS holds for the user, with its relationships, into the local graph at start-up and when the Graph tab opens (at most once a minute). A phone therefore shows what was remembered on a PC, and the other way round. |
| **`GraphAnswerService`** (Ask tab) | Picks the facts within two hops of the entities the question names (or the newest facts), adds NAMS's semantic search over past messages, and asks OpenAI (`Microsoft.Extensions.AI`, low reasoning effort) for a short answer plus the numbers of the facts it used. The Ask tab lists those facts and draws them as a graph. |
| **Graph tab** (`GraphViewModel`, `GraphCanvas`) | Everything on it is the result of the Cypher in its editor, run on the device: the whole graph at first, an example query from the menu, your own query, or the neighbourhood query that *Centre* writes. Results are drawn with Pocket Graph's canvas (force-directed, or radial around a centred entity), or listed as a table when they hold no nodes. A failing query shows relate's error report with a `^` under the problem. Tap an entity for its facts and the memories that mention it. |
| **`CypherWriter`** (Graph tab's *Find*) | Natural-language search: OpenAI writes one read-only Cypher query from the request and a description of the graph (labels, relationship types, the best-connected names). The query is shown in the editor and run; if relate rejects it, the error goes back once for a corrected query. |
| **`RunCypherAsync`** | Runs the Graph tab's queries on their own connection with a 10-second timeout. Each query is planned first (`EXPLAIN`), and anything relate doesn't classify as a read is refused: the local graph is a copy of what NAMS holds. |
| **`SettingsService`** | Keys in SecureStorage, everything else in Preferences, with fallbacks to environment variables and (in Debug builds) keys baked in at build time. Settings take effect without a restart. |

### Where things live

* **On the device:** every memory, and a mirror of the graph, in relate (`…/faraday-graph`). The app is fully
  usable offline for capture and browsing.
* **In NAMS:** the messages, and the entity graph NAMS builds from them (with entity resolution across
  memories and devices). This is the long-term memory; the device graph can be rebuilt from it.
* **In OpenAI:** nothing is stored; it is called to answer questions (and to extract, without a NAMS key).

### The local graph

```cypher
(:Memory {id, text, created, status, error, engine, externalId})
  -[:MENTIONS]->(:Entity:Person|Organization|Location|Event|Object {id, key, name, type, description, imported})
(:Entity)-[:WORKS_FOR|PARTICIPATED_IN|RELATED_TO|… {id, created, memoryId, predicate, confidence, when}]->(:Entity)
```

`key` is the NAMS entity id (or `type:name` from the OpenAI stand-in). A generic `RELATED_TO` from NAMS keeps
NAMS's `predicate` ("located_at"), which the app shows instead of the type. Entities imported by
`NamsGraphSync` are marked `imported` and survive deleting the memories that mention them.

## Throughput

Measured with `LiveThroughputTests` on 8 December 2026: 16 paragraphs (300–1,200 characters) of the Wikipedia
article *Denmark*, run through the hosted NAMS service (free workspace database) into an in-memory relate
graph, from a PC on a home connection. The first 8 run one at a time, as the app does; the other 8 run four at a time.

| | Memories | Failed | Wall time | Memories / min | Latency p50 / p95 | Entities / memory | Facts / memory | relate write |
|---|---|---|---|---|---|---|---|---|
| One at a time | 8 | 0 | 111 s | **4.3** | 14.1 / 16.5 s | 20.8 | 18.0 | 9 ms |
| Four at a time | 8 | 0 | 86 s | **5.6** | 36.7 / 44.5 s | 16.8 | 10.8 | 6 ms |

Where the time goes (all 16 memories):

| NAMS call | Calls | Total | Average |
|---|---|---|---|
| `GET entities/{id}/history`: did this message mention the entity? | 493 | 67.9 s | 138 ms |
| `GET entities/{id}`: relationships | 252 | 33.6 s | 133 ms |
| `GET conversations/{id}/extraction-status`: waiting for extraction | 231 | 33.2 s | 144 ms |
| `GET entities`: recently updated entities | 16 | 3.5 s | 222 ms |
| `POST conversations/{id}/messages` | 16 | 2.6 s | 162 ms |

What the numbers say:

* **relate is not the bottleneck.** Writing a memory's entities and facts takes under 10 ms; everything else is
  NAMS and the network.
* **NAMS extraction takes about 6–10 s per memory,** and NAMS appears to work through a workspace's messages
  largely in turn: four at a time is only 1.3× faster overall, and each memory then waits about 2.5× longer.
  The app processes one memory at a time.
* **Reading back is the cost Faraday controls.** Checking each candidate entity's history was the biggest
  item. Accepting entities whose name occurs in the memory's text without a history lookup, and making the
  remaining lookups four at a time, took the one-at-a-time case from 3.0 to 4.3 memories a minute (p50 latency
  20.1 s → 14.1 s) and cut history lookups from 711 to 493. Most of the remaining lookups are entities that
  earlier memories touched within the one-minute look-back window, which is there to allow for clock
  differences with NAMS.

Asked afterwards, with answers in 5–9 s:

> **What is the currency in Denmark, and tell me about any wars Denmark has been in?**
> Denmark's currency is the krone. Denmark remained neutral in World War I, was invaded by Germany in April 1940
> in World War II (a resistance movement arose in 1943 and Denmark was liberated in May 1945), and in the 19th and
> 17th centuries fought wars including the First Schleswig War (1848) and the Second Schleswig War (after which
> it lost Schleswig-Holstein).
>
> **Which painters belonged to the Skagen artists' colony?**
> Holger Drachmann, Karl Madsen, P.S. Krøyer, Carl Locher and Laurits Tuxen.
>
> **What is the capital of Denmark?**
> Copenhagen is the capital and largest city of the Kingdom of Denmark, located on the island of Zealand.

The answers combine graph facts with NAMS's search over the original paragraphs. The cited facts are listed
with each answer; for the capital, that fact came only from the search, so the fact cited was not relevant.

## Projects

| Project | Contents |
|---|---|
| `src/Faraday.Core` | Domain model (memories, entities, facts, graph snapshots), interfaces, settings |
| `src/Faraday.Infrastructure` | `RelateKnowledgeStore`, `NamsClient`, `NamsKnowledgeExtractor`, `NamsGraphSync`, the OpenAI extractor and `GraphAnswerService`, `MemoryProcessor`, DI registration |
| `src/Faraday.App` | MAUI app: pages Remember / Ask / Graph / Settings and the start-up intro, speech input (CommunityToolkit.Maui), the graph canvas from Pocket Graph |
| `tests/Faraday.Tests` | xUnit: the store against a real in-memory relate database, the NAMS extractor and sync against a fake NAMS, the processor; opt-in live tests against NAMS and OpenAI |

## Build and run

To build it yourself rather than use the [downloads](#try-it-in-five-minutes):

Requirements: .NET 10 SDK with the `maui-android` / `maui-windows` workloads.

```powershell
dotnet test tests/Faraday.Tests                                         # 61 tests; live ones skipped
dotnet build src/Faraday.App -f net10.0-windows10.0.19041.0 -t:Run      # Windows (opens phone-sized; --desktop for a normal window)
dotnet build src/Faraday.App -f net10.0-android -t:Run                  # Android device or emulator
```

**relate on Android.** Relate.Net has no Android native library, so `src/Faraday.App/native/android/` carries
`librelate_ffi.so` for arm64-v8a and x86_64, built with the Android NDK for the Pocket Graph hackathon
(see the README there for how to rebuild it). The csproj packs those and drops the glibc build from the package.

### Speaking

**Typing always works.** 🎤 Speak only fills in the text box, so if the microphone doesn't work, or you'd rather
not speak, type into the box (or edit what was dictated) and press **Remember** or **Ask**. Nothing else depends
on the microphone.

- **Android** uses the phone's own speech recognizer: the words appear while you speak, and a pause ends it. Tested on a Galaxy S21 Ultra (Android 15).
- **Windows** records the default microphone until a 2-second pause (or **Stop**), then OpenAI's
  `gpt-4o-mini-transcribe` writes it down, so it needs the OpenAI key and shows *Transcribing…* for a second or
  two. Windows' built-in speech recognizer only serves packaged apps, and Faraday runs as a plain `.exe`.
  If nothing is heard for 8 seconds, it stops. Check that Windows allows desktop apps to use the microphone
  (Settings → Privacy & security → Microphone) and that the right microphone is the default input.

## Keys

| Key | Where Faraday looks, first match wins |
|---|---|
| OpenAI | Settings tab → environment variable `OpenAIBearerToken` → (**Debug** builds only) the same variable, baked in at build time |
| Neo4j Agent Memory (`nams_…`) | Settings tab → environment variable `NEO4J_NAMS_KEY`, or `NAMS_API_KEY` → (**Debug** builds only) baked in at build time |

Keys typed in Settings are kept in the device's secure storage. Release builds, including the downloads, contain
no keys. Debug builds embed your environment's keys (in a generated file under `obj/`, never committed) so a phone
build works without typing them: **don't give a Debug APK to anyone**.

The other NAMS settings rarely need changing: **Workspace id** only with an admin key, **User id** (default
`faraday-user`; use the same on every device to share one memory), the **confidence cut-off** (default 0.7) and
the **Endpoint** (default `https://memory.neo4jlabs.com/v1`). The OpenAI **Model** defaults to `gpt-5-mini`.

## Live tests

`FARADAY_LIVE_TESTS=1 dotnet test --filter Category=Live` runs the tests that call real services:

| Test | Needs | What it does |
|---|---|---|
| `LiveNamsTests` | `NEO4J_NAMS_KEY` | One memory through the real NAMS into relate |
| `LiveOpenAITests` | `OpenAIBearerToken` | OpenAI extraction, then a question about it |
| `LiveThroughputTests` | both (OpenAI optional) | The throughput run above; writes under its own NAMS user, `faraday-throughput-…` |

## Work to do

* **Shorter read-back window.** Most of the remaining history lookups are for entities that *earlier* memories
  touched within the one-minute look-back, which allows for clock differences with NAMS. Taking the start of
  the window from NAMS's own clock (the `Date` header of the reply that adds the message) would let it shrink to
  a few seconds and remove most of those lookups.
* **Relevant citations.** When an answer comes from NAMS's search over the original text rather than from graph
  facts, the facts it cites can be unrelated (seen for "What is the capital of Denmark?"). Cite the matching
  message instead, or no facts.
* **Relationship quality.** NAMS often files a relationship as a generic `RELATED_TO` or a near miss ("Jim
  participated in Neo4j Aura" for "Jim recommended Neo4j Aura"). The confidence cut-off only partly separates
  good from weak; better relationship types could come from a NAMS ontology for this domain.
* **Incremental sync.** `NamsGraphSync` pulls every entity each time. Pull only what changed since the last
  sync (`from` on `updatedAt`), and fetch details only for those.
* **One conversation per user, not per device.** Each device creates its own NAMS conversation; memories from
  all devices could go into one.
* **Graph readability on a phone.** In the full graph the node names are small; start zoomed to the busiest
  part, or show the neighbourhood of the newest entity.
* **Test data clean-up.** The live tests leave their messages in the NAMS workspace (under their own user ids);
  delete them after a run.

## Credits

The start-up portrait of Michael Faraday is an engraving after a photograph by Dixon & Son, from the Project
Gutenberg eBook *Great Britain and Her Queen* (eText 13103), public domain, via
[Wikimedia Commons](https://commons.wikimedia.org/wiki/File:Michael_Faraday_-_Project_Gutenberg_eText_13103.jpg).
The artwork in [`art/`](art) draws that engraving as a graph: about 5,200 nodes placed where its lines are
darkest, each joined to its nearest neighbours. [`art/graph_portrait.py`](art/graph_portrait.py) regenerates it.

## License

MIT, see [LICENSE](LICENSE). The bundled relate native libraries under `src/Faraday.App/native/android` are
Apache 2.0, see [LICENSE-relate](src/Faraday.App/native/android/LICENSE-relate).

---

> *"It is the great beauty of our science that advancement in it, whether in a degree great or small, instead of
> exhausting the subject of research, opens the doors to further and more abundant knowledge, overflowing with
> beauty and utility."*
>
> Michael Faraday
