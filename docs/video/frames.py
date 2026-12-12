"""The video's frames, 1920 x 1080, in the app's navy and colours. The bottom 160 px stay clear for subtitles.

Usage: python -I frames.py <media_dir with p-*.png> <repo art dir> <out_dir>
"""
import math, sys
from PIL import Image, ImageDraw, ImageFont, ImageFilter

media, art, out = sys.argv[1], sys.argv[2], sys.argv[3]
W, H = 1920, 1080
NAVY, PANEL = (15, 27, 45), (27, 40, 62)
BLUE, WHITE, GREY, SOFT = (141, 184, 240), (255, 255, 255), (154, 167, 186), (214, 224, 238)
PERSON, ORG, LOC, EVENT, OBJ = (247, 151, 103), (201, 144, 192), (229, 83, 75), (255, 196, 84), (76, 142, 218)
F = "C:/Windows/Fonts/"
def font(name, size): return ImageFont.truetype(F + name, size)
TITLE, H1, H2 = font("OpenSans-SemiBold.ttf", 150), font("OpenSans-SemiBold.ttf", 76), font("OpenSans-SemiBold.ttf", 44)
BODY, SMALL, MONO = font("OpenSans-Regular.ttf", 38), font("OpenSans-Regular.ttf", 30), font("CascadiaMono.ttf", 32)


def wrap(d, text, f, width):
    lines, line = [], ""
    for word in text.split():
        trial = (line + " " + word).strip()
        if d.textlength(trial, font=f) <= width: line = trial
        else: lines.append(line); line = word
    return lines + [line]


def block(d, x, y, text, f, fill, width, spacing=1.35):
    for para in text.split("\n"):
        for line in wrap(d, para, f, width):
            d.text((x, y), line, font=f, fill=fill); y += int(f.size * spacing)
        y += int(f.size * 0.45)
    return y


def phone(name, h=860):
    im = Image.open(f"{media}/{name}").convert("RGB").crop((0, 95, 1080, 2290))
    im = im.resize((int(im.width * h / im.height), h), Image.LANCZOS)
    frame = Image.new("RGBA", (im.width + 24, im.height + 24), (0, 0, 0, 0))
    ImageDraw.Draw(frame).rounded_rectangle([0, 0, frame.width - 1, frame.height - 1], 34, fill=(58, 72, 96))
    mask = Image.new("L", im.size, 0)
    ImageDraw.Draw(mask).rounded_rectangle([0, 0, im.width - 1, im.height - 1], 24, fill=255)
    frame.paste(im, (12, 12), mask)
    return frame


def base(heading=None):
    img = Image.new("RGB", (W, H), NAVY)
    d = ImageDraw.Draw(img)
    if heading:
        d.text((120, 70), heading, font=H1, fill=WHITE)
    return img, d


def tab_frame(shot, kicker, title, points):
    img, d = base()
    p = phone(shot)
    px = W - p.width - 160
    sh = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    ImageDraw.Draw(sh).rounded_rectangle([px + 10, 50, px + p.width + 10, 50 + p.height], 34, fill=(0, 0, 0, 150))
    sh = sh.filter(ImageFilter.GaussianBlur(18))
    img.paste(sh, (0, 0), sh)
    img.paste(p, (px, 36), p)
    width = px - 120 - 110
    d.text((120, 150), kicker.upper(), font=SMALL, fill=BLUE)
    y = block(d, 120, 200, title, H1, WHITE, width, 1.2) + 30
    for point in points:
        d.ellipse([120, y + 17, 134, y + 31], fill=BLUE)
        y = block(d, 160, y, point, BODY, SOFT, width - 40)
    return img


frames = {}

# Title
img, d = base()
portrait = Image.open(f"{art}/faraday-graph-portrait.png").convert("RGB").resize((920, 920), Image.LANCZOS)
img.paste(portrait, (40, 20))
d.text((1000, 270), "Faraday", font=TITLE, fill=WHITE)
d.text((1010, 470), "Your memory, as a graph", font=font("OpenSans-Regular.ttf", 56), fill=BLUE)
d.text((1012, 600), "Neo4j Agent Memory  ·  relate  ·  .NET MAUI", font=SMALL, fill=GREY)
d.text((1012, 650), "Android and Windows", font=SMALL, fill=GREY)
frames["title"] = img

frames["remember"] = tab_frame("p-remember.png", "Remember", "Say or type what happened", [
    "Saved on the phone at once, even offline",
    "Neo4j Agent Memory extracts people, places, organizations, events and things",
    "Entity resolution: the same Ann, every time"])
frames["ask"] = tab_frame("p-ask.png", "Ask", "Ask, and see why", [
    "Answers come from your own graph",
    "The facts behind the answer, listed and drawn",
    "Every answer can be checked"])
frames["graph"] = tab_frame("p-graph-find.png", "Graph", "Every view is Cypher", [
    "Search in plain words: OpenAI writes the Cypher",
    "relate runs it on the phone in milliseconds"])
# The query on the phone, legible: as OpenAI wrote it for "Everything connected to Ann".
d = ImageDraw.Draw(frames["graph"])
d.text((120, 560), "Everything connected to Ann", font=BODY, fill=BLUE)
d.rounded_rectangle([120, 625, 1080, 880], 18, fill=(27, 34, 48), outline=(58, 67, 82), width=2)
for i, line in enumerate(["MATCH (e:Entity)", "WHERE toLower(e.name) CONTAINS 'ann'",
                          "MATCH path = (e)-[*1..2]-(other)", "RETURN path LIMIT 200"]):
    d.text((150, 650 + i * 52), line, font=MONO, fill=WHITE)

# Architecture
img, d = base("How it fits together")
def box(x, y, w, h, title, lines, accent):
    d.rounded_rectangle([x, y, x + w, y + h], 26, fill=PANEL, outline=accent, width=4)
    d.text((x + 36, y + 28), title, font=H2, fill=WHITE)
    yy = y + 100
    for line in lines:
        d.text((x + 36, yy), line, font=SMALL, fill=SOFT); yy += 44
def arrow(x1, y1, x2, y2, label, lx, ly):
    d.line([x1, y1, x2, y2], fill=BLUE, width=5)
    a = math.atan2(y2 - y1, x2 - x1)
    for s in (-0.45, 0.45):
        d.line([x2, y2, x2 - 28 * math.cos(a + s), y2 - 28 * math.sin(a + s)], fill=BLUE, width=5)
    d.text((lx, ly), label, font=SMALL, fill=BLUE)
box(120, 230, 700, 620, "On the phone", [
    "Faraday (.NET MAUI)", "Remember · Ask · Graph", "", "Memories saved first,", "sent when there's a network", "",
    "relate: the knowledge graph,", "embedded, Cypher, offline"], PERSON)
box(1160, 200, 640, 330, "Neo4j Agent Memory", [
    "Extraction into entities", "Entity resolution", "Long-term memory, search", "Shared by all your devices"], ORG)
box(1160, 600, 640, 270, "OpenAI", ["Answers from the facts", "Plain words to Cypher", "Speech on Windows"], OBJ)
arrow(830, 360, 1150, 330, "memories", 920, 285)
arrow(1150, 440, 830, 480, "entities + facts", 880, 480)
arrow(830, 700, 1150, 730, "facts + question", 870, 650)
frames["architecture"] = img

# Numbers
img, d = base("Measured, not guessed")
block(d, 120, 190, "16 paragraphs of the Wikipedia article on Denmark, through Neo4j Agent Memory into relate.", BODY, SOFT, 1680)
x = 120
for big, small, col in [("16 / 16", "paragraphs extracted,\nnone failed", PERSON),
                        ("4.3 / min", "memories a minute,\n14 s each", ORG),
                        ("~20 + 18", "entities and facts\nper paragraph", LOC),
                        ("< 10 ms", "for relate to write\neach memory", EVENT)]:
    d.rounded_rectangle([x, 340, x + 400, 680], 26, fill=PANEL)
    d.rectangle([x, 340, x + 400, 352], fill=col)
    d.text((x + 36, 400), big, font=font("OpenSans-SemiBold.ttf", 70), fill=WHITE)
    block(d, x + 36, 530, small, SMALL, GREY, 340, 1.3)
    x += 430
block(d, 120, 740, "Then it answered correctly: the currency, the wars, the Skagen painters, the capital.", BODY, SOFT, 1680)
frames["numbers"] = img

# Try it
img, d = base()
small_portrait = Image.open(f"{art}/faraday-graph-portrait.png").convert("RGB").resize((700, 700), Image.LANCZOS)
img.paste(small_portrait, (1180, 60))
d.text((120, 90), "Try it", font=H1, fill=WHITE)
y = 230
for label, value in [("Android and Windows downloads", "github.com/peter-villadsen/Faraday/releases"),
                     ("Keys, under Settings", "OpenAI, and a free Neo4j Agent Memory key"),
                     ("Source, MIT licence", "github.com/peter-villadsen/Faraday")]:
    d.text((120, y), label, font=SMALL, fill=BLUE)
    d.text((120, y + 44), value, font=font("OpenSans-SemiBold.ttf", 40), fill=WHITE)
    y += 150
d.text((120, 720), "“Work, finish, publish.”", font=font("OpenSans-Italic.ttf", 60), fill=SOFT)
d.text((124, 810), "Michael Faraday", font=SMALL, fill=GREY)
frames["tryit"] = img

for name, im in frames.items():
    im.save(f"{out}/{name}.png")
    print(name)
