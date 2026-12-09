"""Devpost gallery cards for Faraday: 1800 x 1200 (3:2), the app's navy and colours.

Usage: python -I make_cards.py <media_dir> <repo_art_dir> <out_dir>
"""
import sys
from PIL import Image, ImageDraw, ImageFont, ImageFilter

media, art, out = sys.argv[1], sys.argv[2], sys.argv[3]
W, H = 1800, 1200
NAVY = (15, 27, 45)
PANEL = (27, 40, 62)
BLUE = (141, 184, 240)
WHITE = (255, 255, 255)
GREY = (154, 167, 186)
PERSON, ORG, LOC, EVENT, OBJ = (247, 151, 103), (201, 144, 192), (229, 83, 75), (255, 196, 84), (76, 142, 218)
F = "C:/Windows/Fonts/"
def font(name, size): return ImageFont.truetype(F + name, size)
H1, H2, BODY, SMALL, MONO = font("OpenSans-SemiBold.ttf", 70), font("OpenSans-SemiBold.ttf", 40), \
    font("OpenSans-Regular.ttf", 34), font("OpenSans-Regular.ttf", 26), font("CascadiaMono.ttf", 26)


def wrap(d, text, f, width):
    lines, line = [], ""
    for word in text.split():
        trial = (line + " " + word).strip()
        if d.textlength(trial, font=f) <= width: line = trial
        else: lines.append(line); line = word
    lines.append(line)
    return lines


def text_block(d, x, y, text, f, fill, width, spacing=1.35):
    for para in text.split("\n"):
        for line in wrap(d, para, f, width):
            d.text((x, y), line, font=f, fill=fill)
            y += int(f.size * spacing)
        y += int(f.size * 0.5)
    return y


def phone(path):
    """A phone screenshot without the system status and navigation bars, in a rounded frame."""
    im = Image.open(path).convert("RGB")
    im = im.crop((0, 95, im.width, 2290))
    h = 1060
    im = im.resize((int(im.width * h / im.height), h), Image.LANCZOS)
    frame = Image.new("RGBA", (im.width + 24, im.height + 24), (0, 0, 0, 0))
    fd = ImageDraw.Draw(frame)
    fd.rounded_rectangle([0, 0, frame.width - 1, frame.height - 1], 34, fill=(58, 72, 96))
    mask = Image.new("L", im.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, im.width - 1, im.height - 1], 24, fill=255)
    frame.paste(im, (12, 12), mask)
    return frame


def card(kicker, title, body, shot, footer=None):
    img = Image.new("RGB", (W, H), NAVY)
    d = ImageDraw.Draw(img)
    p = phone(shot)
    px = W - p.width - 110
    shadow = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(shadow).rounded_rectangle([px + 10, 70 + 18, px + p.width + 10, 70 + p.height + 18], 34, fill=(0, 0, 0, 140))
    img.paste(shadow.filter(ImageFilter.GaussianBlur(18)), (0, 0), shadow.filter(ImageFilter.GaussianBlur(18)))
    img.paste(p, (px, 70), p)
    width = px - 110 - 100
    d.text((110, 200), kicker.upper(), font=SMALL, fill=BLUE)
    y = text_block(d, 110, 245, title, H1, WHITE, width, 1.2)
    y = text_block(d, 110, y + 20, body, BODY, (214, 224, 238), width)
    if footer: text_block(d, 110, H - 150, footer, SMALL, GREY, width)
    d.text((110, 90), "Faraday", font=H2, fill=WHITE)
    d.text((110 + d.textlength("Faraday", font=H2) + 16, 100), "Your memory, as a graph", font=SMALL, fill=GREY)
    return img


cards = {}

# 1. Title
img = Image.new("RGB", (W, H), NAVY)
portrait = Image.open(f"{art}/faraday-graph-portrait.png").convert("RGB").resize((1200, 1200), Image.LANCZOS)
img.paste(portrait, (-120, 0))
d = ImageDraw.Draw(img)
d.text((1000, 330), "Faraday", font=font("OpenSans-SemiBold.ttf", 140), fill=WHITE)
d.text((1008, 515), "Your memory, as a graph", font=font("OpenSans-Regular.ttf", 50), fill=BLUE)
text_block(d, 1008, 620, "Say what happened. Neo4j Agent Memory turns it into a graph of people, places and "
           "things, mirrored on your phone in relate. Ask a question, and see the facts behind the answer.",
           BODY, (214, 224, 238), 700)
d.text((1008, 1020), "Neo4j Agent Memory  ·  relate  ·  .NET MAUI", font=SMALL, fill=GREY)
d.text((1008, 1060), "Android and Windows", font=SMALL, fill=GREY)
cards["1-faraday"] = img

# 2-4. The tabs
cards["2-remember"] = card(
    "Remember", "Say or type what happened",
    "The memory is saved on the device at once, even offline. Neo4j Agent Memory finds the people, places, "
    "organizations, events and things in it, recognises the ones it has seen before, and the facts that "
    "connect them come back in seconds.",
    f"{media}/p-remember.png",
    "Speak or type. Extraction, entity resolution and long-term memory: Neo4j Agent Memory (NAMS).")
cards["3-ask"] = card(
    "Ask", "Ask, and see why",
    "Faraday answers from your own graph, in a few sentences, and lists the facts the answer rests on, "
    "drawn as a graph. You can check every answer, and see at once when something is missing.",
    f"{media}/p-ask.png",
    "Facts within two hops of what the question names, plus NAMS's search over what you said.")
cards["4-graph"] = card(
    "Graph", "Every view is Cypher",
    "Search in plain words: OpenAI writes the Cypher, relate runs it on the phone in milliseconds, and the query "
    "stays in the editor to read, change and run again. Or pick an example: the best-connected person, how two "
    "people are linked, the least confident facts.",
    f"{media}/p-graph-find.png",
    "Read-only: every query is planned with EXPLAIN first, and anything that would change the graph is refused.")

# 5. Architecture
img = Image.new("RGB", (W, H), NAVY)
d = ImageDraw.Draw(img)
d.text((110, 90), "How it fits together", font=H1, fill=WHITE)
def box(x, y, w, h, title, lines, accent):
    d.rounded_rectangle([x, y, x + w, y + h], 26, fill=PANEL, outline=accent, width=4)
    d.text((x + 34, y + 26), title, font=H2, fill=WHITE)
    yy = y + 92
    for line in lines:
        d.text((x + 34, yy), line, font=SMALL, fill=(214, 224, 238)); yy += 40
def arrow(x1, y1, x2, y2, label, ly):
    d.line([x1, y1, x2, y2], fill=BLUE, width=5)
    import math
    a = math.atan2(y2 - y1, x2 - x1)
    for s in (-0.45, 0.45):
        d.line([x2, y2, x2 - 26 * math.cos(a + s), y2 - 26 * math.sin(a + s)], fill=BLUE, width=5)
    tw = d.textlength(label, font=SMALL)
    d.text(((x1 + x2) / 2 - tw / 2, ly), label, font=SMALL, fill=BLUE)
box(110, 280, 640, 600, "On the phone", [
    "Faraday app (.NET MAUI)", "  Remember · Ask · Graph · Settings", "",
    "Outbox: memories saved first,", "  sent when there is a network", "",
    "relate: the knowledge graph,", "  embedded, queried with Cypher,", "  works offline"], PERSON)
box(1060, 230, 630, 360, "Neo4j Agent Memory", [
    "Extraction into POLE+O entities", "Entity resolution across memories",
    "Long-term memory, semantic search", "Shared by all your devices"], ORG)
box(1060, 680, 630, 330, "OpenAI", [
    "Answers from the facts (Ask)", "Plain words to Cypher (Graph)", "Speech to text on Windows"], OBJ)
arrow(760, 400, 1050, 360, "memories", 318)
arrow(1050, 470, 760, 520, "entities + facts", 535)
arrow(760, 760, 1050, 800, "facts + question", 730)
d.text((110, 1060), "relate writes a memory's entities and facts in under 10 ms; Cypher on the phone answers in 1–5 ms.",
       font=SMALL, fill=GREY)
cards["5-architecture"] = img

# 6. Numbers
img = Image.new("RGB", (W, H), NAVY)
d = ImageDraw.Draw(img)
d.text((110, 90), "Measured, not guessed", font=H1, fill=WHITE)
text_block(d, 110, 200, "16 paragraphs of the Wikipedia article on Denmark, through the hosted Neo4j Agent Memory "
           "service into relate, from a PC on a home connection.", BODY, (214, 224, 238), 1580)
stats = [("16 / 16", "memories extracted,\nnone failed", PERSON),
         ("4.3 / min", "memories, one at a time\n(14 s each, p50)", ORG),
         ("~20 + 18", "entities and facts\nper paragraph", LOC),
         ("< 10 ms", "for relate to write\na memory's graph", EVENT)]
x = 110
for big, small, col in stats:
    d.rounded_rectangle([x, 420, x + 370, 760], 26, fill=PANEL)
    d.rectangle([x, 420, x + 370, 432], fill=col)
    d.text((x + 34, 480), big, font=font("OpenSans-SemiBold.ttf", 64), fill=WHITE)
    text_block(d, x + 34, 600, small, SMALL, GREY, 320, 1.3)
    x += 400
text_block(d, 110, 830, "Then it answered correctly: Denmark's currency and its wars, the painters of the Skagen "
           "colony, and its capital.", BODY, (214, 224, 238), 1580)
d.text((110, 1060), "Read-back from NAMS was the cost Faraday controls: tuning it took throughput from 3.0 to 4.3 memories a minute.",
       font=SMALL, fill=GREY)
cards["6-numbers"] = img

for name, im in cards.items():
    im.save(f"{out}/{name}.png", optimize=True)
    print(name)
