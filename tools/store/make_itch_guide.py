from pathlib import Path
from docx import Document
from docx.enum.section import WD_SECTION
from docx.enum.text import WD_ALIGN_PARAGRAPH, WD_BREAK
from docx.enum.table import WD_TABLE_ALIGNMENT, WD_CELL_VERTICAL_ALIGNMENT
from docx.shared import Inches, Pt, RGBColor
from docx.oxml import OxmlElement
from docx.oxml.ns import qn

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "dist-store" / "CA-VAL-AIM-itchio-publishing-guide.docx"
OUT.parent.mkdir(exist_ok=True)
ACCENT = "FF4655"
DARK = "15232D"
MUTED = "52616B"
LIGHT = "EAF1F2"

doc = Document()
section = doc.sections[0]
section.top_margin = Inches(0.62)
section.bottom_margin = Inches(0.58)
section.left_margin = Inches(0.68)
section.right_margin = Inches(0.68)
styles = doc.styles
styles["Normal"].font.name = "Arial"
styles["Normal"].font.size = Pt(9.5)
styles["Normal"].paragraph_format.space_after = Pt(5)
styles["Normal"].paragraph_format.line_spacing = 1.08
for name, size, color in [
    ("Title", 31, DARK),
    ("Heading 1", 20, DARK),
    ("Heading 2", 13, DARK),
    ("Heading 3", 10.5, ACCENT),
]:
    styles[name].font.name = "Arial"
    styles[name].font.size = Pt(size)
    styles[name].font.color.rgb = RGBColor.from_string(color)
    styles[name].font.bold = True
    styles[name].paragraph_format.space_before = Pt(10)
    styles[name].paragraph_format.space_after = Pt(5)

for section in doc.sections:
    header = section.header.paragraphs[0]
    header.text = "CA-VAL-AIM  /  ITCH.IO + SOCIAL CAMPAIGN"
    header.style = styles["Caption"]
    header.alignment = WD_ALIGN_PARAGRAPH.RIGHT
    footer = section.footer.paragraphs[0]
    footer.alignment = WD_ALIGN_PARAGRAPH.CENTER
    run = footer.add_run("Version 2.17.0  •  Publishing draft  •  Page ")
    run.font.size = Pt(8)
    run.font.color.rgb = RGBColor.from_string(MUTED)
    fld = OxmlElement("w:fldSimple")
    fld.set(qn("w:instr"), "PAGE")
    footer._p.append(fld)


def p(text="", bold=False, size=None, color=None, align=None, italic=False, style=None):
    para = doc.add_paragraph(style=style)
    if align is not None:
        para.alignment = align
    run = para.add_run(text)
    run.bold = bold
    run.italic = italic
    if size:
        run.font.size = Pt(size)
    if color:
        run.font.color.rgb = RGBColor.from_string(color)
    return para


def h(text, level=1):
    return doc.add_heading(text, level=level)


def bullet(text):
    return p(text, style="List Bullet")


def numbered(text):
    return p(text, style="List Number")


def code(text):
    para = doc.add_paragraph()
    para.paragraph_format.left_indent = Inches(0.16)
    para.paragraph_format.right_indent = Inches(0.08)
    para.paragraph_format.space_after = Pt(7)
    shd = OxmlElement("w:shd")
    shd.set(qn("w:fill"), LIGHT)
    para._p.get_or_add_pPr().append(shd)
    run = para.add_run(text)
    run.font.name = "Consolas"
    run.font.size = Pt(8.5)
    return para


def table(headers, rows, widths=None):
    t = doc.add_table(rows=1, cols=len(headers))
    t.alignment = WD_TABLE_ALIGNMENT.CENTER
    t.style = "Table Grid"
    if widths:
        t.autofit = False
        for row in t.rows:
            for i, width in enumerate(widths):
                row.cells[i].width = Inches(width)
    for i, text in enumerate(headers):
        cell = t.rows[0].cells[i]
        cell.text = str(text)
        cell.vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.CENTER
        shd = OxmlElement("w:shd")
        shd.set(qn("w:fill"), DARK)
        cell._tc.get_or_add_tcPr().append(shd)
        for run in cell.paragraphs[0].runs:
            run.bold = True
            run.font.color.rgb = RGBColor(255, 255, 255)
            run.font.size = Pt(8.5)
    for values in rows:
        cells = t.add_row().cells
        for i, value in enumerate(values):
            cells[i].text = str(value)
            cells[i].vertical_alignment = WD_CELL_VERTICAL_ALIGNMENT.TOP
            for para in cells[i].paragraphs:
                para.paragraph_format.space_after = Pt(2)
                for run in para.runs:
                    run.font.size = Pt(8.3)
        if widths:
            for i, width in enumerate(widths):
                cells[i].width = Inches(width)
    doc.add_paragraph().paragraph_format.space_after = Pt(2)
    return t


def page(title, subtitle=None):
    if len(doc.paragraphs) > 2:
        doc.add_page_break()
    h(title, 1)
    if subtitle:
        p(subtitle, color=MUTED, italic=True)


# Cover
p("CA-VAL-AIM", bold=True, size=36, color=DARK)
p("ITCH.IO PUBLISHING GUIDE", bold=True, size=19, color=ACCENT)
p("Complete store fields + five-video English social campaign", size=12, color=MUTED)
p(
    "Version 2.17.0  |  Windows x64  |  Free / open source  |  Draft before publishing",
    bold=True,
    size=10,
)
doc.add_paragraph()
h("Start here", 2)
p(
    "Use this document in order. Every itch.io field has a suggested value or an explicit placeholder. Store copy is in English and ready to paste. Setup, QA, uploads and the final Publish action remain manual: nothing in this package publishes, tags, releases, spends money or uploads content."
)
table(
    ["Delivery", "Filename / folder"],
    [
        (
            "Windows installer",
            "CA-VAL-AIM-2.17.0-Setup.exe (current release filename)",
        ),
        (
            "Main trailer",
            "CA-VAL-AIM-trailer.mp4 — 64.45 s, 1920×1080, 60 fps, English narration/subtitles",
        ),
        ("Cover", "CA-VAL-AIM-cover.png — 630×500"),
        ("Gallery", "Gallery/ — 12 real 1280×720 JPEG captures"),
        (
            "Vertical campaign",
            "Campaign/ — five 20 s 1080×1920 MP4s, SRTs, campaign-plan.md and verification.md",
        ),
        ("Checksums", "SHA256SUMS.txt"),
    ],
    [1.55, 5.35],
)
h("Placeholders to replace", 2)
bullet("https://ca-next-project.itch.io/ca-val-aim — the public itch.io page.")
bullet("https://youtu.be/e2v8cRL274g — the public or unlisted YouTube trailer URL.")
bullet(
    "Review the final cover and video renders before uploading; do not use an earlier rejected cover or an older campaign cut."
)

page(
    "1. Delivery and preflight checklist",
    "Confirm the final files, not a development or stale build.",
)
numbered(
    "Build and test CA-VAL-AIM 2.17.0 with all 13 maps. The current installer filename is CA-VAL-AIM-2.17.0-Setup.exe."
)
numbered(
    "Verify that no .gguf, .part, local-ai, provider key, settings.json, telemetry or user recording entered the delivery."
)
numbered(
    "Review the main trailer, cover, all 12 gallery images and all five vertical videos with sound enabled."
)
numbered(
    "Confirm that the vertical videos have audible English narration and background music. A loudness number alone is not a listening test."
)
numbered(
    "Create the itch.io project as Draft. Do not make it public until the final checklist at the end is complete."
)
h("Package inventory", 2)
bullet("Main installer, trailer, cover and gallery.")
bullet("Campaign/01-sensitivity.mp4 and .srt")
bullet("Campaign/02-ai-coach.mp4 and .srt")
bullet("Campaign/03-mechanics.mp4 and .srt")
bullet("Campaign/04-rewind.mp4 and .srt")
bullet("Campaign/05-get-started.mp4 and .srt")
bullet("Campaign/campaign-plan.md and Campaign/verification.md")
h("Integrity check on Windows", 2)
code(
    "Get-FileHash -Algorithm SHA256 .\\CA-VAL-AIM-2.17.0-Setup.exe\nGet-Content .\\SHA256SUMS.txt"
)
p(
    "The computed installer hash must match the installer line in SHA256SUMS.txt. If the file changes, regenerate the checksum list; never edit a hash to hide a changed or corrupted file."
)

page("2. itch.io — basic project fields", "Suggested values for the Edit project page.")
table(
    ["Field", "Value"],
    [
        ("Title", "CA-VAL-AIM"),
        ("Project URL", "ca-val-aim (itch.io will append your account slug)"),
        (
            "Tagline / short description",
            "Free aim trainer with 400+ drills, 13 maps, a local Coach, timed playlists and sensitivity testing.",
        ),
        ("Classification", "Game"),
        ("Kind of project", "Downloadable"),
        (
            "Release status",
            "Released — stable version 2.17.0; keep the itch page itself in Draft until review is complete",
        ),
        ("Pricing", "$0.00 / free. No purchase, account or subscription is required."),
        ("Platforms", "Windows — downloadable executable"),
        ("Windows file", "CA-VAL-AIM-2.17.0-Setup.exe — not a demo, not a web build"),
        ("Visibility", "Draft initially; Public only after manual approval"),
        ("Comments", "Enabled with manual moderation"),
        (
            "AI-generated content disclosure",
            "Yes — see the exact disclosure text below",
        ),
        ("External support", "GitHub + ca.next.project@gmail.com"),
        (
            "Donations",
            "Optional PayPal link only; no feature is locked behind a donation",
        ),
    ],
    [1.65, 5.25],
)
h("Suggested public URL and support links", 2)
code(
    "https://ca-next-project.itch.io/ca-val-aim\nhttps://github.com/Pyromesis/CA-VAL-AIM\nca.next.project@gmail.com\nhttps://www.paypal.com/ncp/payment/8MEU93SCEPAGN"
)
p(
    "CA-VAL-AIM only opens the PayPal page after an explicit DONATE click in the app. It never initiates or processes a payment automatically. Do not configure automatic payments, paid keys or a paywall."
)

page(
    "3. Paste-ready store description",
    "Use the following as the main long description.",
)
h("Train the way you fight.", 2)
p(
    "CA-VAL-AIM is a free, fan-made Windows aim trainer for VALORANT players and anyone who wants structured FPS practice. It combines more than 400 focused drills, 13 detailed maps and measurable coaching instead of random repetitions."
)
h("Practice with a plan", 2)
bullet(
    "Explore 400+ drills for flicks, tracking, micro-corrections, reaction, crosshair placement, spray, movement and utility."
)
bullet(
    "Fight bots on 13 maps, including Angle Clear and Deathmatch, or follow a guided routine and real timed playlist."
)
bullet(
    "Read an aggregate eight-skill Coach profile with measured evidence, concrete tasks and an offline baseline plan."
)
bullet(
    "Review engagements in 3D Rewind, see what happened and return to the drill that addresses the mistake."
)
bullet(
    "Test a locally calculated sensitivity candidate in matched A/B rounds. The app never invents a sensitivity value or applies it without the test workflow."
)
h("Make the setup yours", 2)
p(
    "On first launch, choose English or Spanish, your training game and whether to use read-only VALORANT configuration or the standard app defaults. VALORANT, CS2, Apex Legends, Overwatch 2, Fortnite, Call of Duty, Rainbow Six Siege and other FPS are available as training intents. Other game choices do not import or simulate those games; CA-VAL-AIM remains VALORANT-specialized while supporting general aim practice."
)
p(
    "Sensitivity, crosshair, keybinds and display settings can be imported from VALORANT read-only. The trainer never changes VALORANT, its configuration, process or anti-cheat. Standard mode uses CA-VAL-AIM defaults and does not read the VALORANT configuration after that choice."
)
h("Optional AI — never required", 2)
p(
    "The local Coach works without an account, key or network. Optional hosted analysis supports NVIDIA, OpenAI, Grok, Anthropic Claude and Google Gemini with your own key, encrypted independently for the current Windows user. Provider charges may apply and there is no automatic fallback or paid retry."
)
p(
    "Optional local AI offers Qwen2.5 0.5B, 1.5B and 7B GGUF downloads plus a pinned llama.cpp Vulkan runtime. Parameters, licences, exact byte counts and SHA-256 hashes are shown before download. Nothing is preinstalled. Downloads and local inference happen only after your action, and all responses pass the same evidence, drill and sensitivity validation. Small models can still fail validation; safety rules are never relaxed."
)
h("Free and open source", 2)
p(
    "CA-VAL-AIM is GPL-3.0-or-later. Source: https://github.com/Pyromesis/CA-VAL-AIM. It is an independent project containing modifications derived from ValTrainer; required copyright and licence notices are preserved. It is not affiliated with or endorsed by Riot Games, the original ValTrainer authors, NVIDIA, OpenAI, xAI, Anthropic, Google or Qwen. VALORANT is a trademark of Riot Games, Inc."
)
p(
    "Bugs and suggestions: ca.next.project@gmail.com or the GitHub issue tracker. Never send passwords or API keys."
)

page("4. Media upload order", "Cover, trailer and the 12-image gallery.")
h("Cover", 2)
bullet(
    "Upload CA-VAL-AIM-cover.png at 630×500. Review it at thumbnail size; the title must remain readable and no HUD or text may be clipped."
)
h("Main trailer", 2)
bullet("File: CA-VAL-AIM-trailer.mp4")
bullet("Duration: 64.45 seconds; 1920×1080 at 60 fps; H.264 video / AAC stereo audio.")
bullet(
    "Audio: English narration synthesized locally with Kokoro af_heart, original procedural music, measured around −14 LUFS and ≤ −1 dBTP."
)
bullet(
    "Subtitles: burned English captions plus a selectable English mov_text track. CA-VAL-AIM-trailer.en.srt is the sidecar."
)
bullet(
    "Upload the trailer to YouTube manually, then paste https://youtu.be/e2v8cRL274g into itch.io. Use an unlisted link for the first review."
)
h("Gallery order and captions", 2)
table(
    ["File", "Suggested caption"],
    [
        ("01-menu.jpg", "Choose a focused drill, routine and training setup."),
        ("02-gridshot.jpg", "Flick and precision practice with measurable results."),
        ("03-deathmatch.jpg", "Deathmatch against bots on detailed maps."),
        (
            "04-angleclear.jpg",
            "Clear one angle at a time and measure overlapping threats.",
        ),
        ("05-mechanics.jpg", "Execution lessons linked directly to drills."),
        ("06-coach.jpg", "An eight-skill Coach profile built from real runs."),
        (
            "07-ai-coach.jpg",
            "Optional aggregate AI analysis with validated evidence and tasks.",
        ),
        ("08-playlist.jpg", "Turn validated tasks into a real timed playlist."),
        (
            "09-sensitivity.jpg",
            "A local sensitivity candidate tested in matched A/B rounds.",
        ),
        ("10-rewind.jpg", "Review the engagement in 3D Rewind."),
        (
            "11-settings-ai.jpg",
            "Optional providers and local downloads with explicit controls.",
        ),
        ("12-results.jpg", "Results, evidence and the next practice step."),
    ],
    [1.45, 5.45],
)

page(
    "5. Five-video social campaign",
    "Vertical, English, sound-on and designed around actual app workflows.",
)
table(
    ["Video", "Purpose and CTA"],
    [
        (
            "01-sensitivity.mp4",
            "Untested sensitivity → matched A/B evidence. CTA: run your own comparison.",
        ),
        (
            "02-ai-coach.mp4",
            "Weak-skill evidence → optional tasks → real playlist. CTA: open Coach.",
        ),
        (
            "03-mechanics.mp4",
            "Angle/mechanics problem → 400+ drills and 13 maps. CTA: choose one skill.",
        ),
        (
            "04-rewind.mp4",
            "A missed engagement → 3D review → practise again. CTA: rewind, review, repeat.",
        ),
        (
            "05-get-started.mp4",
            "Map references and first-run language/game/config choices. CTA: download free.",
        ),
    ],
    [1.55, 5.35],
)
h("Format and production facts", 2)
bullet(
    "Each final video is 20 seconds, 1080×1920, 30 fps, H.264/AAC, with English narration and background music generated locally."
)
bullet(
    "Every video has burned captions, a selectable English subtitle track and a matching .srt sidecar."
)
bullet(
    "Gameplay and UI come from CA-VAL-AIM. Official minimaps are references only; no third-party creator footage or official Riot trailer is presented as our capture."
)
bullet(
    "Narration uses local Kokoro synthesis. Music is original procedural audio, not a copyrighted trending song. For paid advertising, review platform and Riot terms again before spending."
)
bullet(
    "Watch every video with sound on before posting. Check narration in every scene, music ducking, subtitle timing, safe margins and the absence of stale app screens."
)
h("Manual campaign schedule", 2)
p(
    "Use campaign-plan.md for captions, hashtags and a ten-day schedule: day 1 sensitivity, day 3 Coach, day 5 mechanics, day 8 Rewind, day 10 setup. Start organic; compare hook retention rather than claiming guaranteed virality. Useful measures are 2-second/6-second views, completion, saves, shares, profile visits and downloads, not views alone."
)

page(
    "6. Tags, audience and disclosure",
    "Keep discovery accurate rather than stuffing unrelated names.",
)
h("Suggested tags (choose up to 10)", 2)
code(
    "aim training, FPS, VALORANT, aim trainer, free, open source, coach, sensitivity, offline, Windows"
)
h("Audience and content", 2)
table(
    ["Field", "Recommendation"],
    [
        (
            "Target audience",
            "VALORANT players and PC FPS players who want measurable mechanics practice",
        ),
        (
            "Violence",
            "Fantasy target/bot shooting; no blood, gore, dismemberment or realistic suffering",
        ),
        ("Sexual content / drugs / gambling", "None"),
        ("Language", "English and Spanish interface; English videos"),
        (
            "Accessibility",
            "Subtitled trailer and shorts; keyboard/controller UI focus; scalable interface",
        ),
        (
            "Community",
            "Comments enabled; moderate spam, API keys, personal data and hostile content",
        ),
    ],
    [1.6, 5.3],
)
h("Paste-ready AI disclosure", 2)
p(
    "AI-generated content: Yes. The main trailer and vertical campaign use locally synthesized English narration (Kokoro af_heart) and locally generated procedural music. Optional app features can use hosted or local AI to turn measured training data into structured tasks. Local measurements, allowed drills and SensAdvisor remain authoritative; there is no chat, free-form game command execution or AI-invented sensitivity. No AI model is preinstalled in the game."
)
h("Affiliation and fan content", 2)
p(
    "CA-VAL-AIM is an independent fan-made trainer. It is not affiliated with or endorsed by Riot Games or the other named providers and authors. Include the appropriate Riot fan-project notice when required. Do not use Riot logos, official esports branding or another creator's clips. Campaign footage is from the trainer; minimaps remain Riot property and are not presented as CC0 or GPL assets."
)

page(
    "7. AI and local model reference",
    "Optional features must be described without promising quality or hardware performance.",
)
table(
    ["Tier", "Model", "GGUF bytes", "Licence"],
    [
        ("Light", "Qwen2.5 0.5B Instruct Q4_K_M", "491,400,032", "Apache 2.0"),
        ("Medium", "Qwen2.5 1.5B Instruct Q4_K_M", "1,117,320,736", "Apache 2.0"),
        (
            "Large",
            "Qwen2.5 7B Instruct Q4_K_M (2 parts)",
            "4,683,073,632 total",
            "Apache 2.0",
        ),
    ],
    [0.8, 2.75, 1.55, 1.1],
)
p(
    "Runtime: llama.cpp b12868, llama-b12868-bin-win-vulkan-x64.zip, 39,467,608 bytes, MIT. SHA-256: 1f752e73e83deb161133ab79538883525cfc18d8c84a37c4fb61f072ced213e0."
)
p(
    "Model and runtime files are downloaded separately after explicit action and verified before use. The actual game folder must be writable. Protected Program Files installations show an administrator/portable-folder explanation; the app does not elevate silently or substitute AppData while claiming it is the game folder."
)
h("Hardware wording to use", 2)
bullet(
    "Do not promise full-GPU residency, a specific frame rate or a particular response time."
)
bullet(
    "The 7B tier can be uncomfortable on an 8 GB GPU once the game and context/KV cache are included. Use the resource warning, not an unmeasured guarantee."
)
bullet(
    "Provider and local-model quality/latency have not been certified by this publishing package; the included tests are offline request/response and download-lifecycle fixtures."
)
h("Hosted defaults", 2)
table(
    ["Provider", "Default model"],
    [
        ("NVIDIA", "nvidia/nemotron-3.5-bolt-e4b"),
        ("OpenAI", "gpt-6-luna"),
        ("Grok / xAI", "grok-4.3"),
        ("Anthropic", "claude-haiku-5-5"),
        ("Google Gemini", "gemini-3.8-flash"),
    ],
    [2.0, 4.9],
)

page(
    "8. Installation and support text",
    "Paste into a README section or FAQ on the store page.",
)
h("Install", 2)
numbered(
    "Download CA-VAL-AIM-2.17.0-Setup.exe and SHA256SUMS.txt; verify the hash if you want to check integrity."
)
numbered(
    "Run Setup. Windows SmartScreen may warn because the installer is not code-signed; inspect the file and hash instead of bypassing warnings blindly."
)
numbered(
    "Open CA-VAL-AIM and complete first-run language, training-game and configuration-source choices."
)
numbered(
    "If startup shows a black screen, use CA-VAL-AIM (safe graphics), or run CA-VAL-AIM.exe --rendering-method gl_compatibility. The first compatibility start can take about 30 seconds while shaders compile."
)
h("System requirements", 2)
bullet(
    "Windows 10 or 11, 64-bit. Godot and the required .NET runtime are included in the app."
)
bullet(
    "A GPU/driver supported by Godot 4.7; an OpenGL Compatibility shortcut is included."
)
bullet(
    "Enough disk space for the installer, installed app and temporary setup files. Optional local AI needs the additional exact sizes listed above."
)
bullet(
    "No VALORANT installation is required for standard mode or general aim practice. Read-only import is optional."
)
h("Uninstall and data", 2)
p(
    "Use the uninstaller for the installed app. User data is in %APPDATA%\\CA-VAL-AIM; logs are in %APPDATA%\\Godot\\app_userdata\\CA-VAL-AIM\\logs. Portable .NET extraction is under %LOCALAPPDATA%\\data_CaValAim_windows_x86_64. Optional local AI is in local-ai beside the game when the folder is writable. Remove those folders only if you want to delete settings, recordings and optional models too."
)
h("Support and security", 2)
p(
    "Bugs/suggestions: ca.next.project@gmail.com or https://github.com/Pyromesis/CA-VAL-AIM/issues. Include the app version and godot.log when useful. Never include passwords, API keys, account IDs or personal recordings. Security vulnerabilities should go privately to GitHub Security → Report a vulnerability, not to a public issue."
)

page(
    "9. Final review and publish",
    "Complete this checklist manually before changing Draft to Public.",
)
h("Store fields", 2)
bullet(
    "Title, URL, short description, long description, classification, downloadable Windows file, $0 price and Released status are complete."
)
bullet(
    "Cover and all 12 gallery images are the final accepted versions. No rejected cover remains in the upload queue."
)
bullet(
    "https://youtu.be/e2v8cRL274g points to the final 64.45-second trailer, not an old render."
)
bullet(
    "Up to 10 accurate tags are set. AI-generated content is Yes. Community comments are enabled with moderation."
)
bullet(
    "No affiliation with Riot or any provider is implied. GPL, ValTrainer, Riot and third-party notices remain in the installed package."
)
h("Media and campaign", 2)
bullet(
    "The main trailer and each of the five vertical videos has been watched with sound on from beginning to end."
)
bullet(
    "Narration is audible in every scene; background music is audible and ducked; captions are readable and not covered by TikTok controls."
)
bullet(
    "Campaign posts link to https://ca-next-project.itch.io/ca-val-aim. campaign-plan.md has the final captions and schedule; no upload is automated."
)
bullet(
    "No unsupported rank, aim improvement, latency, VRAM, virality or earnings claim appears anywhere."
)
h("Build and privacy", 2)
bullet(
    "CA-VAL-AIM-2.17.0-Setup.exe launches the current 2.17.0 app with all 13 maps. The installer is not the stale earlier build."
)
bullet(
    "First-run setup, DONATE, EMAIL BUG, CHECK FOR UPDATES and the larger menu update button work as manual actions."
)
bullet(
    "No real provider key was called or embedded. No model or runtime was downloaded by the agent. Optional local payloads are not bundled."
)
bullet(
    "SHA256SUMS.txt matches every delivered file. The delivery contains the guide, installer, trailer, cover, gallery and campaign."
)
h("Publish only when ready", 2)
p(
    "Keep the page in Draft for a final private review. When you are satisfied, press Publish yourself. This guide does not publish, create a GitHub release, create a tag, upload to itch.io, TikTok or YouTube, or schedule a paid campaign.",
    bold=True,
    color=ACCENT,
)

# Core properties
doc.core_properties.title = "CA-VAL-AIM — itch.io publishing guide"
doc.core_properties.subject = "Store fields, media and five-video social campaign"
doc.core_properties.author = "Pyromesis"
doc.core_properties.keywords = "CA-VAL-AIM, itch.io, guide, campaign"
doc.core_properties.comments = "Generated locally; no upload or publish action."
doc.save(OUT)
print(OUT)
