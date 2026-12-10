# Faraday

**Your memory, as a graph.**
Say or type what happened, and [Neo4j Agent Memory](https://neo4j.com/labs/agent-memory/) turns it into a knowledge
graph that is mirrored onto your phone in [relate](https://github.com/relatedb/relate), an embedded Cypher database.
Ask a question, and Faraday answers from the graph and shows you the facts it used.

## Elevator pitch

Say what happened. Neo4j Agent Memory turns it into a graph of people, places and things, mirrored on your phone in relate. Ask a question, and see the facts behind the answer.

## Inspiration

In 1812 a young bookbinder's apprentice, Michael Faraday, sat in on Humphry Davy's lectures at the Royal
Institution and wrote down everything, so that he wouldn't forget it. He bound the notes and sent them to Davy, which
helped him become Davy's assistant. We all hear more than we can remember: who recommended what, who works where, what happened
at which meetup.

Notes don't remember connections, and a graph does. "Yesterday Jim recommended Neo4j Aura" is a person, a thing
and a relationship, and Jim will turn up again in other notes. **Neo4j Agent Memory (NAMS)** already does the hard
part for AI agents: extracting entities and relationships, recognising that today's Jim is last week's Jim, and
keeping long-term memory. We wanted to give that same memory to a person, on the phone in their pocket, with the
graph stored on the device so it is fast, private and available offline.

## What it does

- **Remember.** Type, or tap *Speak* and say, what happened. The memory is saved on the phone at once, works
  offline, and is sent to NAMS in the background. A few seconds later the memory shows the people, organizations,
  places, events and things NAMS found in it, and the facts that connect them: *Sara Lindqvist participated in
  Copenhagen .NET meetup*, *Copenhagen .NET meetup located at Copenhagen*.
- **Ask.** "What is the currency in Denmark, and tell me about any wars Denmark has been in?" Faraday picks the facts
  around the people and places the question names, adds NAMS's search over what you told it, and answers in a
  few sentences. It also lists the facts it used and draws them as a graph, so you can see why it said what it said.
- **Graph.** The knowledge graph, and the Cypher behind it. Everything the tab shows is the result of the query
  in its editor, run by relate on the device in a millisecond or two: the whole graph, an example from the menu
  (the best-connected person and their world, how two people are linked, the least confident facts), your own
  Cypher, or the neighbourhood query that tapping *Centre* writes for you. Results are drawn with an icon and
  colour for each kind of entity, or listed as a table, and a mistake gets relate's error report with a `^` under
  it. **Find** searches in plain language: "Where did Sara go, and who does she work for?" becomes Cypher that
  you can read, edit and run again. Tap a node for its facts and the memories that mention it.
- **One memory on every device.** Everything NAMS knows is pulled into the local graph, so the phone shows what
  you remembered on your PC, and the other way round.
- **Settings.** NAMS and OpenAI keys, kept in the device's secure storage, and a confidence cut-off that keeps
  NAMS's weakest guesses out of your graph.

## How we built it

- **.NET 10 MAUI in C#**, one codebase for Android and Windows, written MVVM-style with CommunityToolkit.Mvvm and
  dependency injection.
- **Neo4j Agent Memory does the extraction.** Each memory becomes a message in a NAMS conversation. Faraday waits
  for extraction to finish (`extraction-status`), reads back the entities the message touched with their
  relationships and confidence ratings, and writes them into the local graph. NAMS's entity resolution means that
  memories about the same person land on the same node.
- **relate on the phone, through Relate.Net.** The local graph is plain Cypher. Every write is a `MERGE` on NAMS's
  ids, so a memory that is retried after a dropped connection never creates duplicates:
  ```cypher
  UNWIND $rows AS row
  MERGE (e:Entity {key: row.key})
    ON CREATE SET e.id = 'entity-' + randomUUID(), e.created = datetime()
  SET e.name = row.name, e.type = row.type, e.updated = datetime()
  SET e:Person
  ```
  The Android native library for relate is the one we built with the Android NDK for our previous hackathon
  project, Pocket Graph.
- **An outbox, not a spinner.** Memories are written as *Pending* first. A background processor sends them to NAMS
  one at a time. It backs off and retries when the network or the service is unavailable, and tries again as soon
  as the connection returns. A problem that won't fix itself, such as a bad key, marks the memory *Failed*, with the
  reason and a Retry button.
- **Speaking.** On Android, the phone's own speech recognizer shows the words as you speak. On Windows, the
  app records the microphone with NAudio until you pause, and OpenAI's `gpt-4o-mini-transcribe` writes it down.
- **Answers through Microsoft.Extensions.AI** and an OpenAI model, with structured output: the answer, and the
  numbers of the facts it rests on.
- **Natural-language search writes Cypher, and shows it.** OpenAI gets the request and a description of the
  graph's shape (labels, relationship types, the best-connected names) and returns one query, which runs on
  relate and appears in the editor. If relate rejects it, the error report goes back once for a fix. The Graph
  tab only reads: every query is planned with `EXPLAIN` first, and anything relate doesn't classify as a read is
  refused, because the local graph is a copy of what NAMS holds.
- **The graph view** is Pocket Graph's own canvas on `Microsoft.Maui.Graphics`, with radial and force-directed
  layouts. It uses no graph rendering library.
- **Tests against the real thing.** The store is tested against a real in-memory relate database, and the NAMS
  code against a fake service. Opt-in live tests run the whole pipeline against NAMS and OpenAI, including a
  throughput test that feeds the Wikipedia article on Denmark through it.

## Challenges we ran into

- **Finding out which entities a message produced.** NAMS extracts in the background and resolves entities across
  messages, so "what came out of this memory" isn't a single call. Faraday reads back the recently updated
  entities and keeps those the message mentions. Measuring it showed this check took more than a third of the time,
  so entities named in the text are now accepted at once and the rest are checked in parallel. That took
  throughput from 3.0 to 4.3 memories a minute.
- **Relationship quality.** NAMS sometimes files a relationship as a generic `RELATED_TO`, or close to the meaning
  but not quite ("participated in" for "recommended"). Faraday shows NAMS's own phrase for generic relationships
  ("located at"), and a confidence cut-off filters out the weakest guesses. Choosing that threshold meant reading
  real extractions and their ratings.
- **One memory, several devices.** Each device's graph started with only what was captured on it. Pulling NAMS's
  graph into relate, with imported entities protected from local clean-up, turned NAMS into the shared long-term
  memory it is meant to be.
- **Dictation on Windows.** Windows' speech recognizer served the app nothing: it only works for packaged apps, and
  Faraday runs as a plain `.exe` so it's easy to try. Recording the microphone directly and transcribing with
  OpenAI fixed it, with better accuracy too.
- **Answers you can check.** An early answer to "What did Jim recommend?" said "*You* recommended …". The prompt
  now keeps the people in the facts apart from the user, and a live test checks that the right person is named.

## Accomplishments that we're proud of

- The full loop on a real phone (Galaxy S21 Ultra, Android 15): capture, NAMS extraction, the local relate graph,
  and questions answered with their facts drawn as a graph.
- Measured, not guessed. On 16 paragraphs of the Wikipedia article on Denmark, every memory was extracted. Faraday
  handled 4.3 memories a minute one at a time, at 14 seconds each, with about 20 entities and 18 facts per memory.
  Writing them into relate took under 10 ms. Then it answered correctly what Denmark's currency is, which wars it
  fought, which painters belonged to the Skagen artists' colony, and what its capital is.
- Capture never waits for the network, and nothing is lost or duplicated when the connection drops.

## What we learned

- NAMS is a strong engine for memory: entity resolution across messages, POLE+O types, confidence ratings and
  semantic search over past messages. A memory app on top of it can stay small.
- Pairing a cloud memory with an embedded graph works well. NAMS is the shared long-term memory; relate gives the
  device instant, offline Cypher over the same graph.
- Showing the facts behind an answer changes how much you trust it, and shows at once when the graph is missing
  something.

## What's next

- Take the start of the read-back window from NAMS's own clock, which should remove most of the remaining
  lookups.
- Pull only what changed since the last sync, and use one NAMS conversation per person rather than per device.
- A NAMS ontology for personal memories, for more precise relationships such as `RECOMMENDED` and `WORKS_FOR`.
- Cite the original memory when an answer comes from NAMS's search rather than from graph facts.
- iOS, alongside Android and Windows.

## Try it

| Run on | Do this |
|---|---|
| Windows 10/11 x64 | Download `Faraday-windows-x64.zip` from the [latest release](https://github.com/peter-villadsen/Faraday/releases/latest), unzip it and run `Faraday/Faraday.App.exe`. Self-contained: nothing to install. It isn't code-signed, so choose **More info → Run anyway** if Windows asks. |
| An Android phone or emulator | Install `Faraday-android.apk` from the [latest release](https://github.com/peter-villadsen/Faraday/releases/latest) (allow "install unknown apps"). |

Then open **Settings**, paste the keys and tap **Save**:

- **OpenAI API key**: needed for answers, plain-language search and speech on Windows. Without a NAMS key, OpenAI
  also does the extraction, so this one key is enough to try everything.
- **Neo4j Agent Memory key** (`nams_…`, free): sign in at <https://memory.neo4jlabs.com>, let it set up your
  database, and create an API key. With it, NAMS does the extraction and keeps the long-term memory.

On Windows, the environment variables `OpenAIBearerToken` and `NEO4J_NAMS_KEY` work instead.

Then: on **Remember**, tap **Example** and **Remember** (a few times, for more). On **Ask**, try "What did Jim
recommend?" On **Graph**, pick an example query, tap a node and **Centre**, or **Find** "who works at Neo4j", and
look at the Cypher behind it. 🎤 Speak is optional: if the microphone doesn't work, type instead. Every control
has a tooltip. The [README](README.md#try-it-in-five-minutes) has the same steps, and how to build from source.

## Products, tools and AI used

- **Neo4j Agent Memory (NAMS)**, the hosted service at memory.neo4jlabs.com, with a free provisioned Neo4j
  database. Used through its REST API: conversations and messages, extraction status, entities with their
  relationships, confidence and history, and semantic search over messages.
- **relate** (embedded graph database), through **Relate.Net 1.5.0**. Cypher with `MERGE … ON CREATE SET`,
  `UNWIND` over parameter lists, dynamic labels set after normalisation, `randomUUID()`, `datetime()`, and
  multi-statement transactions, with separate reader and writer connections. Uses our Android build of relate's
  native library from Pocket Graph.
- **Third-party tools and libraries:** .NET 10, .NET MAUI, Microsoft.Maui.Graphics, CommunityToolkit.Mvvm,
  CommunityToolkit.Maui (speech-to-text on Android), NAudio (recording on Windows), Microsoft.Extensions.AI with the OpenAI provider, xUnit, the Android SDK,
  and the Open Sans font (SIL OFL). The portrait of Michael Faraday is a public-domain engraving after a
  photograph by Dixon & Son, via Wikimedia Commons. The throughput test downloads the Wikipedia article *Denmark*
  when it runs.
- **AI in the product:** NAMS's extraction, which NAMS runs itself, and an OpenAI model (gpt-5-mini) through
  Microsoft.Extensions.AI for answering questions, and for extraction when no NAMS key is set. On Windows, OpenAI's
  gpt-4o-mini-transcribe turns dictation into text.
- **AI used to build it:** Claude Code (Anthropic's Claude Opus models) wrote most of the code, documentation and
  artwork, to the author's design, decisions and review. The demo video's narration is the author's own voice,
  cloned with ElevenLabs.

## Built with

Neo4j Agent Memory · relate · Relate.Net · Cypher · C# · .NET MAUI · Microsoft.Extensions.AI · OpenAI · CommunityToolkit.Mvvm · CommunityToolkit.Maui · NAudio
