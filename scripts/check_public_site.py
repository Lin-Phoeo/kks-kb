"""Check the public static artifact, without reading Git history or private inputs."""

import argparse
from collections import Counter
from html import unescape
from html.parser import HTMLParser
import json
from pathlib import Path
import re
import stat
import struct
import sys
from urllib.parse import quote, unquote, urljoin, urlsplit
from xml.etree import ElementTree
import zlib

from public_updates import validate_updates


ORIGIN = "https://lin-phoeo.github.io"
BASE_PATH = "/kks-kb/"
REQUIRED = {
    "index.html", "catalog/index.html", "progress/index.html", "guide/index.html",
    "assets/site.css", "assets/app.js", "data/catalog.json", "data/updates.json",
    "about/index.html", "404.html", "sitemap.xml", "robots.txt",
    "assets/favicon.svg", "assets/projector-on.png",
    "assets/projector-off.png", "assets/PROVENANCE.md",
}
OPTIONAL = {".nojekyll"}
THEME_SCRIPT = (
    "try{const t=localStorage.getItem('kks-public-guide:theme');"
    "if(t==='dark')document.documentElement.dataset.theme='dark'}catch{}"
)
SVG_TAGS = {"svg", "path", "rect", "circle", "ellipse", "line", "polyline", "polygon", "g", "title", "desc"}
SVG_ATTRS = {
    "xmlns", "viewbox", "width", "height", "x", "y", "x1", "y1", "x2", "y2", "rx", "ry",
    "cx", "cy", "r", "d", "points", "fill", "fill-rule", "fill-opacity", "stroke", "stroke-width",
    "stroke-linecap", "stroke-linejoin", "stroke-opacity", "opacity", "transform", "class", "id",
    "role", "aria-hidden", "aria-label", "focusable", "preserveaspectratio",
}
SLUG = re.compile(r"[A-Za-z0-9][A-Za-z0-9_-]*\Z")
DETAIL_PAGE = re.compile(r"plugins/([A-Za-z0-9][A-Za-z0-9_-]*)/index\.html\Z")
PRIVATE_MARKERS = (
    (re.compile(r"\bfile\s*:", re.I), "file URL"),
    (re.compile(r"(?<![\w])[A-Za-z]:[/\\]"), "Windows drive path"),
    (re.compile(r"\\\\(?:[\w.-]+[\\/]|\?\\)"), "UNC/device path"),
    (re.compile(r"\b(?:[\w-]+\.)*(?:discord(?:app)?\.(?:com|net)|discord\.gg)\b", re.I),
     "Discord URL or attachment host"),
    (re.compile(r"\b(?:discord|community)[\s_./\\-]*(?:chat[\s_-]*)?"
                r"(?:archives?|exports?|dumps?)\b", re.I), "community archive marker"),
    (re.compile(r"DiscordChatExporter|chatlog__(?:message|attachment|author)", re.I),
     "chat export marker"),
)
MARKUP = re.compile(r"<\s*/?\s*[a-z][a-z0-9:.-]*(?:\s[^<>]*|\s*/?)>", re.I)
SAFE_TAGS = set("""
html head title meta link body header footer nav main section article aside div span
h1 h2 h3 h4 h5 h6 p a ul ol li dl dt dd table caption colgroup col thead tbody tfoot
tr th td blockquote pre code kbd samp var em strong b i u s small sub sup mark time
abbr cite q dfn br hr wbr img picture source figure figcaption details summary
button input label select option optgroup datalist output progress meter fieldset
legend form script noscript dialog
""".split())
JS_SINKS = re.compile(
    r"\b(?:innerHTML|outerHTML|insertAdjacentHTML|srcdoc)\b|"
    r"\bdocument\s*(?:\.\s*(?:write|writeln)\b|\[\s*['\"](?:write|writeln)['\"]\s*\])|"
    r"\beval\s*\(|\b(?:new\s+)?Function\s*\(|"
    r"\bset(?:Timeout|Interval)\s*\(\s*['\"`]|"
    r"\bsetAttribute\s*\(\s*['\"]on\w+['\"]",
    re.I,
)
CSS_URL = re.compile(r"url\(\s*(?:\"([^\"]*)\"|'([^']*)'|([^)]*?))\s*\)", re.I)
CSS_IMPORT = re.compile(r"@import\s+['\"]([^'\"]+)['\"]", re.I)


def decoded(value):
    """Inspect entity/percent-encoded paths as well as their literal forms."""
    for _ in range(3):
        result = unquote(unescape(value))
        if result == value:
            break
        value = result
    return value


class Page(HTMLParser):
    def __init__(self, site, name):
        super().__init__(convert_charrefs=True)
        self.site = site
        self.name = name
        self.ids = set()
        self.in_script = False
        self.script_kind = ""
        self.script_text = []
        self.svg_depth = 0
        self.has_html = False
        self.form_depth = 0

    def fail(self, message):
        self.site.fail(self.name, message)

    def handle_starttag(self, tag, attrs):
        if tag == "svg":
            self.svg_depth += 1
        if self.svg_depth:
            self.site.check_svg_element(self.name, tag, attrs)
        elif tag not in SAFE_TAGS:
            self.fail(f"unapproved HTML element <{tag}>")
        self.has_html |= tag == "html"
        values = dict(attrs)
        if len(values) != len(attrs):
            self.fail("duplicate HTML attributes")
        for key, value in attrs:
            if key.startswith("on") or key in {"srcdoc", "formaction", "formmethod", "ping", "background"}:
                self.fail(f"unsafe HTML attribute {key}")
            if key == "style":
                declarations = [re.sub(r"\s+", "", part.lower()) for part in (value or "").split(";") if part.strip()]
                if not declarations or any(part not in {"list-style:none", "padding:0", "margin:0"} for part in declarations):
                    self.fail("only fixed list reset inline styles are allowed")
            if value is not None:
                self.site.check_text(self.name, value)
            if key == "id" or (tag == "a" and key == "name"):
                if value:
                    if key == "id" and value in self.ids:
                        self.fail("duplicate HTML id")
                    self.ids.add(value)
            if key in {"href", "src", "poster"} and value is not None:
                canonical = tag == "link" and (values.get("rel") or "").lower() == "canonical"
                target = self.site.add_url(self.name, value, external=(tag == "a" and key == "href"),
                                           absolute_site=canonical)
                if canonical and target != ("index.html" if self.name == "404.html" else self.name):
                    self.fail("canonical URL must identify this page at the production origin")
                if tag == "script" and key == "src" and target != "assets/app.js":
                    self.fail("only the reviewed assets/app.js script is allowed")
                if tag == "a" and target and DETAIL_PAGE.fullmatch(target):
                    self.site.navigation.setdefault(self.name, set()).add(target)
            if key in {"data-updates-url", "data-progress-url"} and value is not None:
                target = self.site.add_url(self.name, value)
                expected = "data/updates.json" if key == "data-updates-url" else "progress/index.html"
                if target != expected:
                    self.fail("notice endpoint must refer to the local reviewed resource")
            if key == "data-version" and tag == "dialog":
                self.site.notice_versions.setdefault(self.name, []).append(value)
            if key == "action" and tag != "form":
                self.fail("action is only allowed on GET search forms")
            if key == "srcset" and value:
                for candidate in value.split(","):
                    parts = candidate.split()
                    if parts:
                        self.site.add_url(self.name, parts[0])
        if tag == "meta" and "http-equiv" in values:
            self.fail("http-equiv meta directives are not allowed")
        if tag == "link" and "import" in (values.get("rel") or "").lower().split():
            self.fail("HTML imports are not allowed")
        if tag == "input" and (values.get("type") or "").lower() in {"image", "file"}:
            selection_import = (self.name == "catalog/index.html" and values.get("type") == "file"
                                and values.get("id") == "selection-import"
                                and values.get("accept") == ".json,application/json"
                                and not self.form_depth and not values.get("form") and not values.get("name"))
            if not selection_import:
                self.fail("only the local catalog selection JSON picker is allowed")
        if tag == "form":
            self.form_depth += 1
            if (values.get("method") or "get").lower() != "get":
                self.fail("only GET search forms are allowed")
            target = self.site.add_url(self.name, values.get("action") or "", root_site=True)
            if target != "catalog/index.html":
                self.fail("search forms must target the local catalog")
        if tag == "script":
            kind = (values.get("type") or "").lower()
            if kind == "application/json":
                self.script_kind = "json"
                if values.get("src") or values.get("id") != "catalog-data" or self.name != "catalog/index.html":
                    self.fail("only the catalog-data JSON block is allowed")
            elif kind in {"", "module", "text/javascript"}:
                self.script_kind = "external" if values.get("src") else "theme"
            else:
                self.script_kind = "invalid"
                self.fail("unapproved script type")
            self.script_text = []
            self.in_script = True

    def handle_startendtag(self, tag, attrs):
        self.handle_starttag(tag, attrs)
        if tag == "script":
            self.fail("script elements must have an explicit closing tag")
        else:
            self.handle_endtag(tag)

    def handle_endtag(self, tag):
        if tag == "form":
            self.form_depth = max(0, self.form_depth - 1)
        if tag == "script":
            content = "".join(self.script_text).strip()
            if self.script_kind == "theme" and content != THEME_SCRIPT:
                self.fail("inline code must exactly match the fixed theme initializer")
            elif self.script_kind == "external" and content:
                self.fail("external scripts must not contain inline code")
            elif self.script_kind == "json":
                data = self.site.parse_json(self.name, content)
                if not isinstance(data, list):
                    self.fail("catalog-data must be a JSON array")
                else:
                    self.site.inline_catalogs.append(data)
            self.in_script = False
        if tag == "svg":
            self.svg_depth = max(0, self.svg_depth - 1)

    def handle_data(self, data):
        if self.in_script:
            self.script_text.append(data)


class SiteCheck:
    def __init__(self, root, expected_count=374, max_site_mib=25, max_file_mib=5,
                 max_page_kib=512):
        self.root = Path(root)
        self.expected_count = expected_count
        self.max_site = max_site_mib * 1024 * 1024
        self.max_file = max_file_mib * 1024 * 1024
        self.max_page = max_page_kib * 1024
        self.errors = []
        self.files = {}
        self.pages = {}
        self.links = []
        self.navigation = {}
        self.inline_catalogs = []
        self.catalog = []
        self.total_bytes = 0
        self.catalog_count = 0
        self.updates = None
        self.notice_versions = {}

    def fail(self, name, reason):
        # Never echo matched content: a rejected artifact can contain private data.
        message = f"{name}: {reason}"
        if message not in self.errors:
            self.errors.append(message)

    def check_text(self, name, text):
        text = decoded(text)
        for pattern, reason in PRIVATE_MARKERS:
            if pattern.search(text):
                self.fail(name, reason)

    def add_url(self, source, value, external=False, absolute_site=False, root_site=False):
        value = unescape(value).strip()
        self.check_text(source, value)
        if re.search(r"[\x00-\x20\x7f\\]", value):
            self.fail(source, "URL contains whitespace, controls or backslashes")
            return None
        try:
            url = urlsplit(value)
            if absolute_site and not url.scheme:
                self.fail(source, "metadata URL must be absolute at the production origin")
                return None
            if url.scheme:
                if absolute_site:
                    if (url.scheme != "https" or url.netloc.lower() != "lin-phoeo.github.io"
                            or not url.path.startswith(BASE_PATH) or url.query or url.fragment):
                        self.fail(source, "metadata URL must use the exact production origin and base path")
                        return None
                    value = url.path
                    url = urlsplit(value)
                else:
                    if url.scheme in {"http", "https"}:
                        if not url.hostname or url.username or url.password:
                            self.fail(source, "malformed external URL")
                        elif url.hostname.lower() == "lin-phoeo.github.io":
                            self.fail(source, "site navigation must be relative to /kks-kb/")
                        elif not external:
                            self.fail(source, "remote embedded resources are not allowed")
                    elif url.scheme not in {"mailto", "tel"} or not external:
                        self.fail(source, "unsafe or unsupported URL scheme")
                    return None
            root_allowed = (absolute_site or source == "404.html" or root_site) and value.startswith(BASE_PATH)
            if (value.startswith("/") and not root_allowed) or url.netloc:
                self.fail(source, "root/protocol-relative URL is not portable under /kks-kb/")
                return None
            path = unquote(url.path)
            if re.search(r"[\x00-\x1f\x7f\\]", path) or "%" in path:
                self.fail(source, "ambiguous encoded URL path")
                return None
            absolute = urlsplit(urljoin(ORIGIN + BASE_PATH + quote(source), path))
            if absolute.netloc != "lin-phoeo.github.io" or not absolute.path.startswith(BASE_PATH):
                self.fail(source, "relative URL escapes the repository base path")
                return None
            target = unquote(absolute.path[len(BASE_PATH):])
        except ValueError:
            self.fail(source, "malformed URL")
            return None
        if target not in self.files:
            index = target.rstrip("/") + "/index.html" if target else "index.html"
            if index not in self.files:
                self.fail(source, "local URL target missing (including directory index or exact case)")
                return None
            target = index
        fragment = unquote(url.fragment).split(":~:text=", 1)[0]
        self.links.append((source, target, fragment))
        return target

    def collect_files(self):
        if self.root.is_symlink() or self.root.is_junction() or not self.root.is_dir():
            self.fail("site", "output must be an existing regular directory")
            return
        def walk_error(error):
            raise error

        for directory, dirs, files in self.root.walk(follow_symlinks=False, on_error=walk_error):
            for entry in list(dirs):
                folder = directory / entry
                if folder.is_symlink() or folder.is_junction():
                    self.fail("site", "symbolic links/junctions are not allowed")
                    dirs.remove(entry)
            for entry in sorted(files):
                path = directory / entry
                name = path.relative_to(self.root).as_posix()
                info = path.lstat()
                if path.is_symlink() or not stat.S_ISREG(info.st_mode) or info.st_nlink != 1:
                    self.fail("site", "only regular files without symbolic or hard links are allowed")
                    continue
                if name not in REQUIRED | OPTIONAL and not DETAIL_PAGE.fullmatch(name):
                    self.fail("site", "unexpected file outside the public output contract")
                    continue
                self.check_text("site", name)
                self.total_bytes += info.st_size
                self.files[name] = path
                if info.st_size > self.max_file:
                    self.fail(name, "file exceeds size budget")
                if name.endswith(".html") and info.st_size > self.max_page:
                    self.fail(name, "HTML page exceeds size budget")
                if name == ".nojekyll":
                    if info.st_size:
                        self.fail(name, "marker must be empty")
                elif not info.st_size:
                    self.fail(name, "empty output file")
        for name in sorted(REQUIRED - self.files.keys()):
            self.fail(name, "required output missing")
        if self.total_bytes > self.max_site:
            self.fail("site", "total uncompressed size exceeds budget")

    def check_png(self, name, data):
        if not data.startswith(b"\x89PNG\r\n\x1a\n"):
            self.fail(name, "expected a PNG image")
            return
        offset = 8
        chunks = []
        while offset + 12 <= len(data):
            length = struct.unpack_from(">I", data, offset)[0]
            kind = data[offset + 4:offset + 8]
            end = offset + 12 + length
            if end > len(data) or zlib.crc32(data[offset + 4:end - 4]) != int.from_bytes(data[end - 4:end], "big"):
                self.fail(name, "invalid PNG chunk size/checksum")
                return
            # Captures are pixels only; private text/EXIF and trailing payloads do not belong here.
            if kind not in {b"IHDR", b"IDAT", b"IEND", b"PLTE", b"tRNS", b"gAMA", b"sRGB", b"cHRM", b"pHYs"}:
                self.fail(name, "PNG metadata must be removed before publication")
            chunks.append(kind)
            offset = end
            if kind == b"IEND":
                if length or offset != len(data):
                    self.fail(name, "PNG contains a trailing payload")
                break
        if not chunks or chunks[0] != b"IHDR" or chunks[-1] != b"IEND" or b"IDAT" not in chunks:
            self.fail(name, "incomplete PNG image")
        if "assets/PROVENANCE.md" not in self.files:
            self.fail(name, "projector evidence requires assets/PROVENANCE.md")

    def check_json_values(self, name, value):
        if isinstance(value, dict):
            for key, item in value.items():
                self.check_json_values(name, key)
                self.check_json_values(name, item)
        elif isinstance(value, list):
            for item in value:
                self.check_json_values(name, item)
        elif isinstance(value, str):
            self.check_text(name, value)
            if MARKUP.search(decoded(value)):
                self.fail(name, "catalog strings must be plain text, not raw HTML")

    def parse_json(self, name, text):
        try:
            data = json.loads(text)
        except (ValueError, RecursionError):
            self.fail(name, "invalid JSON")
            return None
        try:
            self.check_json_values(name, data)
        except RecursionError:
            self.fail(name, "JSON is nested too deeply")
            return None
        return data

    def check_catalog(self, text):
        name = "data/catalog.json"
        catalog = self.parse_json(name, text)
        if isinstance(catalog, dict):
            arrays = [catalog[key] for key in ("records", "items", "plugins") if key in catalog]
            entries = arrays[0] if len(arrays) == 1 else None
        else:
            entries = catalog
        if not isinstance(entries, list):
            self.fail(name, "expected an array, or an object with one records/items/plugins array")
            return
        self.catalog = entries
        self.catalog_count = len(entries)
        if self.catalog_count != self.expected_count:
            self.fail(name, f"expected {self.expected_count} entries, found {self.catalog_count}")
        slugs = []
        for entry in entries:
            slug = entry.get("slug") if isinstance(entry, dict) else None
            if not isinstance(slug, str) or not SLUG.fullmatch(slug):
                self.fail(name, "each entry needs a safe single-segment slug")
            else:
                slugs.append(slug)
        if any(count > 1 for count in Counter(slugs).values()):
            self.fail(name, "duplicate catalog slugs")
        expected_pages = {f"plugins/{slug}/index.html" for slug in slugs}
        actual_pages = {path for path in self.files if DETAIL_PAGE.fullmatch(path)}
        if expected_pages != actual_pages:
            self.fail(name, "catalog slugs and directly accessible plugin index pages differ")
        if len(actual_pages) != self.expected_count:
            self.fail("plugins", f"expected {self.expected_count} detail pages, found {len(actual_pages)}")

    def check_svg_element(self, name, tag, attrs):
        if tag not in SVG_TAGS:
            self.fail(name, "SVG may only contain static drawing elements")
        for key, value in attrs:
            if key not in SVG_ATTRS or re.search(r"url\s*\(|[\\<>]", value or "", re.I):
                self.fail(name, "SVG attribute is outside the static icon contract")
            if key == "xmlns" and value != "http://www.w3.org/2000/svg":
                self.fail(name, "unexpected SVG namespace")

    def check_xml(self, name, text):
        if re.search(r"<!DOCTYPE|<!ENTITY", text, re.I):
            self.fail(name, "XML entities and doctypes are not allowed")
            return
        try:
            root = ElementTree.fromstring(text)
        except ElementTree.ParseError:
            self.fail(name, "invalid XML")
            return
        if name.endswith(".svg"):
            if root.tag != "{http://www.w3.org/2000/svg}svg":
                self.fail(name, "expected an SVG root")
            for node in root.iter():
                self.check_svg_element(name, node.tag.removeprefix("{http://www.w3.org/2000/svg}"),
                                       [(key.lower(), value) for key, value in node.attrib.items()])
        else:
            ns = "{http://www.sitemaps.org/schemas/sitemap/0.9}"
            if root.tag != ns + "urlset":
                self.fail(name, "expected a sitemap urlset")
            for location in root.iter(ns + "loc"):
                self.add_url(name, location.text or "", absolute_site=True)

    def check_catalog_projection(self):
        expected = {f"plugins/{r['slug']}/index.html" for r in self.catalog
                    if isinstance(r, dict) and isinstance(r.get("slug"), str) and SLUG.fullmatch(r["slug"])}
        if self.navigation.get("catalog/index.html", set()) != expected:
            self.fail("catalog/index.html", "static catalog must link every entry before JavaScript runs")
        if len(self.inline_catalogs) != 1:
            self.fail("catalog/index.html", "expected exactly one catalog-data JSON block")
        else:
            projection = self.inline_catalogs[0]
            if len(projection) != self.catalog_count:
                self.fail("catalog/index.html", "catalog-data count differs from the full catalog")
            fields = ("id", "slug", "name", "author", "version", "summary", "category", "scope", "status", "updated", "tags")
            expected_rows = [{key: r.get(key, "") for key in fields} for r in self.catalog if isinstance(r, dict)]
            actual_rows = [{key: r.get(key, "") for key in fields} for r in projection if isinstance(r, dict)]
            if actual_rows != expected_rows or len(actual_rows) != len(projection):
                self.fail("catalog/index.html", "catalog-data fields/order differ from the public JSON")

    def check_updates_projection(self):
        if self.updates is None:
            self.fail("data/updates.json", "No valid public updates")
            return
        progress = self.pages.get('progress/index.html')
        expected = {'round-' + r['id'] for r in self.updates['rounds']}
        if progress is None or {x for x in progress.ids if x.startswith('round-') and x not in {'round-list','round-count','round-search','round-phase','round-status','round-order','round-reset','round-empty','round-hash-note'}} != expected:
            self.fail("progress/index.html", "Timeline must render every round exactly once")
        a = self.updates['announcement']
        versions = [a['id']] if a is not None else []
        for name in self.pages:
            if self.notice_versions.get(name, []) != versions:
                self.fail(name, "Notice version differs from public update data")

    def run(self):
        try:
            self.collect_files()
            for name, path in sorted(self.files.items()):
                if path.stat().st_size > self.max_file or name == ".nojekyll":
                    continue
                if name.endswith(".png"):
                    self.check_png(name, path.read_bytes())
                    continue
                try:
                    text = path.read_text(encoding="utf-8")
                except UnicodeError:
                    self.fail(name, "output must be valid UTF-8 text")
                    continue
                self.check_text(name, text)
                if name.endswith(".html"):
                    page = Page(self, name)
                    self.pages[name] = page
                    page.feed(text)
                    page.close()
                    if not page.has_html or page.in_script:
                        self.fail(name, "incomplete HTML document")
                elif name == "data/catalog.json":
                    self.check_catalog(text)
                elif name == "data/updates.json":
                    data = self.parse_json(name, text)
                    try:
                        self.updates = validate_updates(data)
                        for r in self.updates['rounds']:
                            for link in r['links']:
                                self.add_url('index.html', link['url'], external=True)
                    except (ValueError, TypeError, KeyError):
                        self.fail(name, "Public update contract failed; details withheld")
                elif name.endswith((".svg", ".xml")):
                    self.check_xml(name, text)
                elif name == "robots.txt":
                    for line in text.splitlines():
                        key, _, value = line.partition(":")
                        if key.lower() == "sitemap":
                            self.add_url(name, value.strip(), absolute_site=True)
                elif name == "assets/app.js":
                    if JS_SINKS.search(text):
                        self.fail(name, "unsafe DOM HTML or dynamic code sink; use textContent/DOM nodes")
                elif name == "assets/site.css":
                    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
                    if re.search(r"expression\s*\(|-moz-binding|(?<![-\w])behavior\s*:|\\", text, re.I):
                        self.fail(name, "CSS must not contain active rules or escaped tokens")
                    for match in CSS_URL.finditer(text):
                        self.add_url(name, next(value for value in match.groups() if value is not None))
                    for match in CSS_IMPORT.finditer(text):
                        self.add_url(name, match.group(1))
            for source, target, fragment in self.links:
                if fragment and target in self.pages and fragment not in self.pages[target].ids:
                    self.fail(source, "local HTML fragment target missing")
            self.check_catalog_projection()
            self.check_updates_projection()
        except OSError:
            self.fail("site", "output could not be read completely")
        return self


def positive_int(value):
    number = int(value)
    if number <= 0:
        raise argparse.ArgumentTypeError("must be a positive integer")
    return number


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--site", "--output", type=Path, default=Path("_site"))
    parser.add_argument("--expected-count", type=positive_int, default=374)
    parser.add_argument("--max-site-mib", type=positive_int, default=25)
    parser.add_argument("--max-file-mib", type=positive_int, default=5)
    parser.add_argument("--max-page-kib", type=positive_int, default=512)
    args = parser.parse_args(argv)
    result = SiteCheck(args.site, args.expected_count, args.max_site_mib,
                       args.max_file_mib, args.max_page_kib).run()
    for error in result.errors:
        print(f"ERROR {error}", file=sys.stderr)
    print(f"Public site: {len(result.files)} files, {len(result.pages)} HTML pages, "
          f"{result.catalog_count}/{result.expected_count} catalog entries, "
          f"{result.total_bytes / (1024 * 1024):.2f} MiB, "
          f"{len(result.errors)} violations")
    return 1 if result.errors else 0


if __name__ == "__main__":
    sys.exit(main())
