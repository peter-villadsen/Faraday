**Faraday: your memory, as a graph.** Say or type what happened; Neo4j Agent Memory turns it into a knowledge graph
that lives on your device in relate, an embedded Cypher database.

| Run on | Do this |
|---|---|
| Windows 10/11 x64 | Download `Faraday-windows-x64.zip`, unzip it and run `Faraday/Faraday.App.exe`. Self-contained: no .NET or other installs. Windows may warn that the app is unrecognised (it isn't code-signed): choose **More info → Run anyway**. It opens phone-sized; start it with `--desktop` for a normal window. |
| An Android phone (arm64) or emulator (x86_64) | Install `Faraday-android.apk` (allow "install unknown apps"). It is signed with a development key, fine for sideloading. |

**Keys.** The downloads contain no keys. Under **Settings**, enter a Neo4j Agent Memory key (free, from
<https://memory.neo4jlabs.com>) and an OpenAI key. Then on **Remember**, tap **Example** and **Remember**, look at
**Graph**, and ask on **Ask**: "What did Jim recommend?" 🎤 Speak is optional: you can always type instead.

**If Remember says the Neo4j Agent Memory database is unavailable:** the free database is removed after a few days
without use (a snapshot is kept). Sign in at <https://memory.neo4jlabs.com> and set the database up again, restoring
the snapshot if offered, then tap **Retry** on the memory. Or clear the Neo4j Agent Memory key under Settings, and
OpenAI extracts instead. Nothing on the device is lost either way.
