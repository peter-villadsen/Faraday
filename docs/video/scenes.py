"""The Faraday demo video: one entry per frame. `say` is sent to the voice; `show` is the subtitle text, sentence for
sentence (the same number of sentences, so each subtitle takes the timing of its spoken sentence)."""

SCENES = [
    dict(id="S1", frame="title",
         show="In 1812, a bookbinder's apprentice called Michael Faraday wrote down every lecture he heard, so he "
              "wouldn't forget. We all hear more than we can remember. Faraday is a memory that keeps the "
              "connections: as a graph.",
         say="In eighteen twelve, a bookbinder's apprentice called Michael Faraday wrote down every lecture he heard, "
             "so he wouldn't forget. We all hear more than we can remember. Faraday is a memory that keeps the "
             "connections: as a graph."),
    dict(id="S2", frame="remember",
         show="Say or type what happened. Faraday saves it on the phone at once, even offline, and sends it to Neo4j "
              "Agent Memory. Seconds later, the people, places and organizations come back, with the facts that "
              "connect them. And Agent Memory knows that today's Ann is last week's Ann.",
         say="Say or type what happened. Faraday saves it on the phone at once, even offline, and sends it to Neo four "
             "J Agent Memory. Seconds later, the people, places and organizations come back, with the facts that "
             "connect them. And Agent Memory knows that today's Ann is last week's Ann."),
    dict(id="S3", frame="architecture",
         show="That knowledge graph is mirrored onto the phone, into relate, an embedded Cypher database. So your "
              "memory is yours, it's fast, and it works offline. And every device you use shares the same memory.",
         say="That knowledge graph is mirrored onto the phone, into Relate, an embedded Cypher database. So your "
             "memory is yours, it's fast, and it works offline. And every device you use shares the same memory."),
    dict(id="S4", frame="ask",
         show="Ask in plain words. Faraday answers from your graph, and shows the facts it used, drawn as a graph. "
              "So you can check every answer.",
         say="Ask in plain words. Faraday answers from your graph, and shows the facts it used, drawn as a graph. "
             "So you can check every answer."),
    dict(id="S5", frame="graph",
         show="The Graph tab shows the Cypher behind every view. Search in plain words, and OpenAI writes the query. "
              "Relate runs it on the phone, in under two milliseconds. Read it, change it, run it again.",
         say="The Graph tab shows the Cypher behind every view. Search in plain words, and Open A I writes the query. "
             "Relate runs it on the phone, in under two milliseconds. Read it, change it, run it again."),
    dict(id="S6", frame="numbers",
         show="We measured it on the Wikipedia article on Denmark. Every paragraph was extracted, with about twenty "
              "entities and eighteen facts each. Relate writes each one in under ten milliseconds.",
         say="We measured it on the Wikipedia article on Denmark. Every paragraph was extracted, with about twenty "
             "entities and eighteen facts each. Relate writes each one in under ten milliseconds."),
    dict(id="S7", frame="tryit",
         show="Faraday runs on Android and Windows. Download it from the GitHub release, add your keys, and tell it "
              "what happened. As Faraday put it: work, finish, publish.",
         say="Faraday runs on Android and Windows. Download it from the GitHub release, add your keys, and tell it "
             "what happened. As Faraday put it: work, finish, publish."),
]
