#!/usr/bin/env python3
"""Prompt/ 문서(.md)를 읽기용 HTML 사본으로 변환한다.

사용: python Tools/md2html.py "Prompt/Plan/Implementation Plan.md" [...]
각 .md 옆에 같은 이름의 .html을 만든다. 원본은 .md이며 .html은 직접 고치지 않는다.

지원 문법(이 저장소 문서가 쓰는 범위): # ~ ####, 문단, - / 1. 목록(한 단계 들여쓰기),
표, ``` 코드 블록, `code`, **bold**, [text](link).
"""
import html
import re
import sys
from pathlib import Path

STYLE = """
:root{--bg:#f6f7f9;--card:#fff;--ink:#1c2430;--mute:#5b6878;--line:#dfe3ea;--acc:#1f5fbf;--code:#eef1f6;--th:#f0f3f8}
@media (prefers-color-scheme:dark){:root{--bg:#14181e;--card:#1b2129;--ink:#e4e8ee;--mute:#9aa6b6;--line:#2c3542;--acc:#7fb0ff;--code:#252d38;--th:#222a34}}
*{box-sizing:border-box}
body{margin:0;background:var(--bg);color:var(--ink);font:15px/1.7 "Malgun Gothic","Apple SD Gothic Neo","Noto Sans KR",system-ui,sans-serif}
.wrap{display:grid;grid-template-columns:230px minmax(0,1fr);gap:28px;max-width:1240px;margin:0 auto;padding:28px 20px 80px}
nav{position:sticky;top:20px;align-self:start;font-size:13.5px;border-left:2px solid var(--line);padding-left:14px}
nav a{display:block;color:var(--mute);text-decoration:none;padding:3px 0}
nav a:hover{color:var(--acc)}
main{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:34px 40px}
h1{font-size:26px;margin:0 0 6px;line-height:1.3}
h2{font-size:19px;margin:38px 0 10px;padding-top:18px;border-top:1px solid var(--line);scroll-margin-top:16px}
h3{font-size:16px;margin:26px 0 8px;color:var(--acc);scroll-margin-top:16px}
h4{font-size:15px;margin:20px 0 6px;scroll-margin-top:16px}
p{margin:8px 0}
ul,ol{margin:8px 0;padding-left:22px}
li{margin:3px 0}
main{min-width:0;overflow-wrap:anywhere}
code{background:var(--code);border-radius:4px;padding:1px 5px;overflow-wrap:anywhere;font:13px/1.5 Consolas,"D2Coding",monospace}
pre{background:var(--code);border-radius:8px;padding:12px 14px;overflow-x:auto}
pre code{background:none;padding:0}
.tw{overflow-x:auto;margin:10px 0}
table{border-collapse:collapse;width:100%;font-size:14px}
th,td{border:1px solid var(--line);padding:6px 10px;text-align:left;vertical-align:top}
th{background:var(--th);white-space:nowrap}
td:first-child{white-space:nowrap}
@media (max-width:860px){.wrap{grid-template-columns:minmax(0,1fr);padding:16px}nav{position:static;border:0;padding:0;columns:2}main{padding:22px 16px}td:first-child{white-space:normal;word-break:keep-all;overflow-wrap:normal}th{word-break:keep-all;overflow-wrap:normal}}
@media print{nav{display:none}.wrap{display:block;padding:0}main{border:0;padding:0}body{background:#fff}}
"""


def inline(text: str) -> str:
    parts = re.split(r"(`[^`]+`)", text)
    out = []
    for part in parts:
        if part.startswith("`") and part.endswith("`") and len(part) > 1:
            out.append("<code>" + html.escape(part[1:-1]) + "</code>")
            continue
        s = html.escape(part, quote=False)
        s = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", s)
        s = re.sub(r"\[([^\]]+)\]\(([^)]+)\)", r'<a href="\2">\1</a>', s)
        out.append(s)
    return "".join(out)


def split_row(line: str):
    line = line.strip()
    if line.startswith("|"):
        line = line[1:]
    if line.endswith("|"):
        line = line[:-1]
    return [c.strip() for c in line.split("|")]


LIST_RE = re.compile(r"^(\s*)([-*]|\d+\.)\s+(.*)$")


def render_list(lines, i):
    """연속된 목록 줄을 중첩 목록으로 변환한다. (html, 다음 인덱스)"""
    items = []  # (indent, ordered, text)
    while i < len(lines):
        m = LIST_RE.match(lines[i])
        if m:
            items.append((len(m.group(1)), m.group(2)[0].isdigit(), m.group(3)))
            i += 1
        elif lines[i].startswith("  ") and lines[i].strip() and items:
            ind, o, t = items[-1]
            items[-1] = (ind, o, t + " " + lines[i].strip())
            i += 1
        else:
            break

    def build(idx, base):
        tag = "ol" if items[idx][1] else "ul"
        out = [f"<{tag}>"]
        while idx < len(items) and items[idx][0] >= base:
            ind, _, text = items[idx]
            if ind > base:
                sub, idx = build(idx, ind)
                out[-1] = out[-1][: -len("</li>")] + sub + "</li>"
                continue
            out.append("<li>" + inline(text) + "</li>")
            idx += 1
        out.append(f"</{tag}>")
        return "".join(out), idx

    res, _ = build(0, items[0][0])
    return res, i


def convert(md: str):
    lines = md.splitlines()
    body, nav = [], []
    title = None
    sec = 0
    i = 0
    while i < len(lines):
        line = lines[i]
        if not line.strip():
            i += 1
            continue
        if line.startswith("```"):
            buf = []
            i += 1
            while i < len(lines) and not lines[i].startswith("```"):
                buf.append(lines[i])
                i += 1
            i += 1
            body.append("<pre><code>" + html.escape("\n".join(buf)) + "</code></pre>")
            continue
        m = re.match(r"^(#{1,4})\s+(.*)$", line)
        if m:
            level, text = len(m.group(1)), m.group(2).strip()
            if level == 1:
                title = title or text
                body.append(f"<h1>{inline(text)}</h1>")
            else:
                sec += 1
                body.append(f'<h{level} id="s{sec}">{inline(text)}</h{level}>')
                if level == 2:
                    nav.append(f'<a href="#s{sec}">{html.escape(text)}</a>')
            i += 1
            continue
        if line.lstrip().startswith("|") and i + 1 < len(lines) and re.match(r"^\s*\|?\s*:?-{3,}", lines[i + 1]):
            head = split_row(line)
            i += 2
            rows = []
            while i < len(lines) and lines[i].lstrip().startswith("|"):
                rows.append(split_row(lines[i]))
                i += 1
            t = ["<div class=\"tw\"><table><thead><tr>"]
            t += [f"<th>{inline(c)}</th>" for c in head]
            t.append("</tr></thead><tbody>")
            for r in rows:
                t.append("<tr>" + "".join(f"<td>{inline(c)}</td>" for c in r) + "</tr>")
            t.append("</tbody></table></div>")
            body.append("".join(t))
            continue
        if LIST_RE.match(line):
            res, i = render_list(lines, i)
            body.append(res)
            continue
        buf = [line.strip()]
        i += 1
        while (i < len(lines) and lines[i].strip() and not lines[i].startswith(("#", "```"))
               and not lines[i].lstrip().startswith("|") and not LIST_RE.match(lines[i])):
            buf.append(lines[i].strip())
            i += 1
        body.append("<p>" + inline(" ".join(buf)) + "</p>")
    return title or "Document", nav, body


def main(paths):
    for p in paths:
        src = Path(p)
        title, nav, body = convert(src.read_text(encoding="utf-8"))
        doc = (
            "<!doctype html>\n<html lang=\"ko\">\n<head>\n<meta charset=\"utf-8\">\n"
            "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">\n"
            f"<title>{html.escape(title)}</title>\n<style>{STYLE}</style>\n</head>\n<body>\n"
            f"<div class=\"wrap\">\n<nav>{''.join(nav)}</nav>\n<main>\n"
            + "\n".join(body)
            + "\n</main>\n</div>\n</body>\n</html>\n"
        )
        dst = src.with_suffix(".html")
        dst.write_text(doc, encoding="utf-8")
        print(f"{src} -> {dst}")


if __name__ == "__main__":
    if len(sys.argv) < 2:
        sys.exit(__doc__)
    main(sys.argv[1:])
