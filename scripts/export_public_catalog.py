"""Export a reviewed public projection; never copy private descriptions or evidence.

All input files must be named explicitly. No filesystem discovery, network access,
installation reads, or implicit home-directory paths are used. The editorial JSON
contains independently written public text, keyed by an opaque catalogue identity.
Run with --check to validate without writing. Output is catalog.json + audit.json.
"""

import argparse
from collections import Counter
from copy import deepcopy
import hashlib
import json
from pathlib import Path
import re
import sys
from urllib.parse import unquote, urlsplit, urlunsplit


SCHEMA = "kks-public-catalog/v1"
CATEGORIES = {
    "摄影与渲染", "姿势与骨骼", "动画与声音", "场景与物件", "角色与衣装",
    "界面与效率", "资源与文件管理", "开发与基础依赖", "外部制作工具", "技术参考",
}
SCOPES = {"studio", "maker", "game", "tool", "reference"}
STATUSES = {"verified", "installed", "available", "unverified", "missing", "deferred"}
NO_STEPS = "当前资料只核对用途/来源，具体步骤请查作者说明。"
FIELDS = {
    "id", "slug", "name", "author", "version", "summary", "category", "scope",
    "status", "verification", "dependencies", "cautions", "sections", "sources",
}
OPTIONAL_FIELDS = {"selected_index", "updated", "tags"}
OFFICIAL_SITES = {
    "cetol.me", "assetripper.com", "sklx.club", "peraperavrc.github.io",
    "yuppiyuppiko.crd.co", "actiondawg.itch.io",
}
PRIVATE_PATTERN = re.compile(
    r"(?i)(?:(?<![a-z])[a-z]:[\\/]|file:/{2}|\\\\|/Users/|/home/|\.scratch|"
    r"AppData|Administrator|KKS-Plugin-Library|archive_paths|installed_artifacts|"
    r"discord|pawchive|kemono|AZee|cdn\.|mediafire|mega\.nz|"
    r"(?:^|\s)[0-9]{17,20}(?:\s|$)|\b[0-9a-f]{32,64}\b|"
    r"<@!?[0-9]+>|Bearer\s|sk-[A-Za-z0-9]{16,}|"
    r"(?:api[_-]?key|access[_-]?token|password|cookie)\s*[:=])"
)
NARRATIVE_PATTERN = re.compile(
    r"原帖|原文摘录|聊天记录|群友|群成员|提问者|委托发布者|Deleted User|"
    r"账号失效|已付款|付款失败|下载授权|会员专属|本机路径|现装.{0,8}[0-9a-f]{4,}…",
    re.I,
)


class ExportError(ValueError):
    pass


def require(condition, message):
    if not condition:
        raise ExportError(message)


def read_json(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def public_id(private_id):
    digest = hashlib.sha256(("kks-public-v1\0" + private_id).encode()).hexdigest()
    return "kks-" + digest[:12]


def tutorial_fragments(text):
    """Conservative draft extraction for editorial review, never an auto-publish path.

    Retain menu/parameter/save instructions, discard local history and evidence
    sentences. Absolute paths are dropped as whole sentences, not partially masked.
    The export uses the reviewed editorial file instead of calling this function.
    """
    if not isinstance(text, str):
        return []
    text = re.sub(r"\[([^\]]+)\]\([^)]*\)", r"\1", text)
    chunks = re.split(r"[。；\n]+|(?<=\.)\s+(?=[A-Z])", text)
    blocked = re.compile(
        r"本轮|本次|本机|现装|归档|原件|桌面|回执|第\d+批|第\d+页|"
        r"SHA|哈希|字节|digest|源码head|tag与main|同号|已核|已验|实测|"
        r"未测|未运行|未安装|未下载|已下载|未读取|未取得|已取得|未执行|"
        r"已存|原帖|社区|成员|作者消息|附件消息|旧卡署名|真人|"
        r"价格|US\$|最低\$|税费|结账|付款|订阅|会员|账号|"
        r"私人|用户决定|本报告|本条|本卡|\b(?:Run\d+|\d+/\d+)\b|"
        r"\b(?=[0-9a-f]{4,}\b)(?=[0-9a-f]*[0-9])(?=[0-9a-f]*[a-f])[0-9a-f]{4,}\b|"
        r"https?://|file:|(?<![a-z])[a-z]:[\\/]|\.scratch|"
        r"无新升级|不重复|没有新的|不能当本|保持当前|暂不|未来.*批准|"
        r"获准|按用户|本地.*修|准确.*修订|不能.*已验|未.*验证|已.*通过",
        re.I,
    )
    fragments = []
    for chunk in chunks:
        chunk = chunk.strip(" -*`\t")
        if len(chunk) < 12 or blocked.search(chunk) or PRIVATE_PATTERN.search(chunk):
            continue
        chunk = chunk.replace("当前配置", "参考配置").replace("当前默认", "参考默认")
        if chunk not in fragments:
            fragments.append(chunk.rstrip("。") + "。")
    return fragments


def official_url(value):
    """Accept author pages, never binaries, private links or redirect parameters."""
    if not isinstance(value, str):
        return None
    try:
        u = urlsplit(value)
        host = (u.hostname or "").lower()
        decoded = unquote(value)
        if (u.scheme != "https" or u.username or u.password or u.port
                or u.query or re.search(
                    r"discord|pawchive|kemono|cdn\.|/chat(?:/|$)|/members?(?:/|$)|"
                    r"/checkout|/payment|/join(?:/|$)|/subscribe|/login", decoded, re.I)):
            return None
        parts = [p for p in u.path.split("/") if p]
        if host == "github.com":
            if len(parts) < 2 or parts[0].lower() in {"lin-phoeo", "newbie7586"}:
                return None
            # An upstream landing page is preferable to a direct binary URL.
            if len(parts) >= 5 and parts[2:4] == ["releases", "download"]:
                parts = parts[:2] + ["releases", "tag", parts[4]]
                return "https://github.com/" + "/".join(parts)
            if any(p in {"issues", "pull", "discussions", "commit"} for p in parts[2:]):
                return None
            if re.search(r"\b[0-9a-f]{32,64}\b", u.path, re.I):
                return "https://github.com/" + "/".join(parts[:2])
        elif host == "api.github.com":
            if len(parts) < 3 or parts[0] != "repos":
                return None
            return official_url("https://github.com/" + "/".join(parts[1:3]))
        elif host == "gitgoon.dev":
            # These are author-maintained projects, not the organisation mirror.
            if len(parts) < 2 or parts[0] not in {"rnetiks", "Starstorm", "Njaecha", "lotsofbears"}:
                return None
            return "https://gitgoon.dev/" + "/".join(parts[:2])
        elif host == "codeberg.org":
            if len(parts) < 2 or parts[0].lower() != "sauceke":
                return None
            return "https://codeberg.org/" + "/".join(parts[:2])
        elif host in {"patreon.com", "www.patreon.com"}:
            if not parts or any(p in {"messages", "membership", "shop"} for p in parts):
                return None
        elif host == "booth.pm" or host.endswith(".booth.pm"):
            if "items" not in parts:
                return None
        elif host not in OFFICIAL_SITES:
            return None
        if re.search(r"\.(?:zip|dll|exe|png|jpg|jpeg|webp|mp4|pdf)$", u.path, re.I):
            return None
        if re.search(r"\b[0-9a-f]{32,64}\b", u.path, re.I):
            return None
        if host == "assetripper.com" and "/premium/get" in u.path:
            return None
        return urlunsplit(("https", host, u.path, "", u.fragment))
    except ValueError:
        return None


def validate_public(catalog):
    require(set(catalog) == {"schema", "updated", "records", "selected"}, "Invalid top-level schema")
    require(catalog["schema"] == SCHEMA, "Unknown schema")
    require(re.fullmatch(r"\d{4}-\d{2}-\d{2}", catalog["updated"]), "Invalid update date")
    ids, slugs = set(), set()
    for r in catalog["records"]:
        require(FIELDS <= set(r) <= FIELDS | OPTIONAL_FIELDS, "Invalid record fields")
        if "selected_index" in r:
            require(type(r["selected_index"]) is int and 1 <= r["selected_index"] <= 41,
                    "Invalid selection index")
        if "updated" in r:
            require(isinstance(r["updated"], str) and re.fullmatch(r"\d{4}-\d{2}-\d{2}", r["updated"]),
                    "Invalid record update date")
        if "tags" in r:
            require(isinstance(r["tags"], list) and len(r["tags"]) <= 24 and
                    all(isinstance(tag, str) and 0 < len(tag) <= 100 for tag in r["tags"]),
                    "Invalid public search tags")
        require(re.fullmatch(r"kks-[0-9a-f]{12}", r["id"]), "Invalid public identity")
        require(re.fullmatch(r"[a-z0-9]+(?:-[a-z0-9]+)*", r["slug"]), "Invalid slug")
        require(r["id"] not in ids and r["slug"] not in slugs, "Duplicate identity or slug")
        ids.add(r["id"])
        slugs.add(r["slug"])
        for key in ("name", "author", "version", "summary", "verification"):
            require(isinstance(r[key], str), "Expected string field")
        require(len(r["summary"]) >= 12, "Summary lacks useful content")
        require(r["category"] in CATEGORIES and r["scope"] in SCOPES, "Invalid category or scope")
        require(r["status"] in STATUSES, "Invalid status")
        for key in ("dependencies", "cautions"):
            require(isinstance(r[key], list) and all(isinstance(x, str) and x.strip() for x in r[key]),
                    "Invalid string list")
        require(isinstance(r["sections"], list) and len(r["sections"]) >= 1, "Missing editorial sections")
        for s in r["sections"]:
            require(set(s) == {"title", "body"} and isinstance(s["title"], str) and s["title"].strip(),
                    "Invalid section")
            body = s["body"]
            require(isinstance(body, (str, list)), "Invalid section body")
            lines = [body] if isinstance(body, str) else body
            require(lines and all(isinstance(x, str) and x.strip() for x in lines), "Empty section body")
            require(sum(len(x) for x in lines) >= 12, "Section lacks useful content")
            require(not any(re.search(r"</?[A-Za-z][^>]*>", x) for x in lines),
                    "Raw markup is not allowed in section text")
        for s in r["sources"]:
            require(set(s) == {"label", "url"} and isinstance(s["label"], str) and s["label"].strip(),
                    "Invalid source")
            require(official_url(s["url"]) == s["url"], "Source outside public author allowlist")
        if not r["sources"]:
            require("无公开地址" in json.dumps(r["sections"], ensure_ascii=False), "Missing source boundary")
        serialized = json.dumps(r, ensure_ascii=False)
        require(not re.search(r"</?[A-Za-z][^>]*>", serialized), "Raw markup in public record")
        require(not PRIVATE_PATTERN.search(serialized), "Private content detected in public record")
        require(not NARRATIVE_PATTERN.search(serialized), "Private narrative detected in public record")
    for item in catalog["selected"]["items"]:
        require(item["id"] in ids and item["slug"] in slugs, "Selected item missing from catalog")


def export(args):
    # Reading is intentionally restricted to the explicit CLI input files.
    raw = read_json(args.records)
    selected = read_json(args.selected)
    acceptance = read_json(args.acceptance)
    editorial = read_json(args.editorial)
    usage = args.usage.read_text(encoding="utf-8-sig")
    guides = {k: p.read_text(encoding="utf-8-sig") for k, p in args.guide}
    require(isinstance(raw, list) and len(raw) == 258, "Expected the complete 258-record catalogue")
    raw_by_id = {public_id(r["id"]): r for r in raw}
    require(len(raw_by_id) == len(raw), "Input identities are not unique")
    profiles = {r["id"]: r for r in editorial["records"]}
    require(len(profiles) == 258 and set(profiles) == set(raw_by_id), "Editorial coverage differs from input")
    require(selected["total"] == 41 and len(selected["items"]) == 41, "Invalid selected set")
    counts = Counter(x["status"] for x in selected["items"])
    require(dict(counts) == selected["counts"], "Selected counts do not match items")
    require(counts == Counter(verified=19, keep=9, hold=6, missing=4, test=2, unproven=1),
            "Selected evidence changed; review editorial state before exporting")
    latest = acceptance["verified"]
    require(len(latest) == 15 and sum(v["checks"] for v in latest.values()) == 398,
            "Latest Studio evidence changed; review before exporting")
    require(acceptance["date"] == editorial["updated"] == "2026-12-01", "Evidence dates do not match")
    selected_by_id = {public_id(x["id"]): x for x in selected["items"]}
    require(len(selected_by_id) == 41 and set(selected_by_id) <= set(profiles), "Selected identities do not match")
    for key, markers in editorial.get("guide_checks", {}).items():
        require(key in guides and all(m in guides[key] for m in markers), "Latest guide evidence missing or changed")
    for marker in editorial["usage_checks"]:
        require(marker in usage, "Usage guide is older than the reviewed evidence")

    records = []
    rejected_sources = 0
    for identity, p in profiles.items():
        source = raw_by_id[identity]
        r = {k: deepcopy(v) for k, v in p.items() if k in FIELDS | OPTIONAL_FIELDS}
        require(FIELDS <= set(r), "Editorial record missing required fields")
        eligible = {u for s in source.get("sources", []) if isinstance(s, dict)
                    if (u := official_url(s.get("url")))}
        rejected_sources += sum(not official_url(s.get("url")) for s in source.get("sources", [])
                                if isinstance(s, dict))
        require(all(s["url"] in eligible for s in r["sources"]), "Editorial source is not an eligible input source")
        if identity in selected_by_id:
            item = selected_by_id[identity]
            require(r.get("selected_index") == item["index"], "Selection index differs from ledger")
            expected = {"verified": "verified", "keep": "installed", "hold": "deferred",
                        "missing": "missing", "test": "deferred", "unproven": "unverified"}[item["status"]]
            require(r["status"] == expected, "Selected public status disagrees with current evidence")
            key = str(item["index"])
            if key in latest:
                require(item["status"] == "verified", "Latest verification disagrees with selected ledger")
                evidence = latest[key]
                expected_evidence = p.get("latest_evidence")
                require(expected_evidence is not None, "Latest verification requires reviewed wording")
                # Check only scope/limits/counts. Never export run directories, hashes or PIDs.
                require(expected_evidence["checks"] == evidence["checks"], "Latest check count changed")
                require(all(m in evidence["scope"] for m in expected_evidence["scope_markers"]),
                        "Latest verification scope changed")
                require(all(m in evidence["limits"] for m in expected_evidence["limit_markers"]),
                        "Latest verification limits changed")
        records.append(r)

    records.sort(key=lambda r: r["slug"])
    by_id = {r["id"]: r for r in records}
    selected_public = {
        "total": 41, "verified": counts["verified"], "retained": counts["keep"],
        "deferred": counts["hold"], "missing": counts["missing"],
        "maker_deferred": counts["test"], "missing_sample": counts["unproven"],
        "studio_verified": len(latest), "studio_checks": sum(v["checks"] for v in latest.values()),
        "verification": "19 项只表示所述目标已验证；其中最新 Studio 验收覆盖 15 项、398 项检查。采用原厂角色与隔离场景，自动驱动原生操作，不代表全部目录、所有功能或日常组合通过。",
        "items": [{"index": x["index"], **{k: by_id[public_id(x["id"])][k]
                     for k in ("id", "slug", "name", "status", "verification")}}
                  for x in sorted(selected["items"], key=lambda x: x["index"])],
    }
    catalog = {"schema": SCHEMA, "updated": editorial["updated"], "records": records, "selected": selected_public}
    validate_public(catalog)
    missing_steps = sorted(r["slug"] for r in records
                           if any(NO_STEPS in json.dumps(s["body"], ensure_ascii=False) for s in r["sections"]))
    review_slugs = set(editorial.get("remaining_steps_review", []))
    missing_review_slugs = review_slugs & set(missing_steps)
    audit = {
        "input_records": len(raw), "exported_records": len(records), "selected_records": 41,
        "selected_verified": counts["verified"], "latest_studio_verified": len(latest),
        "latest_studio_checks": sum(v["checks"] for v in latest.values()),
        "categories": dict(sorted(Counter(r["category"] for r in records).items())),
        "scopes": dict(sorted(Counter(r["scope"] for r in records).items())),
        "statuses": dict(sorted(Counter(r["status"] for r in records).items())),
        "public_sources": sum(len(r["sources"]) for r in records),
        "records_without_public_source": sum(not r["sources"] for r in records),
        "rejected_input_source_urls": rejected_sources,
        "scope_boundary_records": sum(p.get("scope_boundary", False) for p in profiles.values()),
        "private_fields_omitted": sum(len(set(r) - {"id", "install_status_code", "sources"}) for r in raw),
        "tutorial_sections": sum(len(r["sections"]) for r in records),
        "records_with_documented_steps": len(records) - len(missing_steps),
        "records_without_documented_steps": len(missing_steps),
        "missing_steps_slugs": missing_steps,
        "remaining_steps_review": {
            "total": len(review_slugs),
            "documented": len(review_slugs - missing_review_slugs),
            "source_only": len(missing_review_slugs),
            "source_only_slugs": sorted(missing_review_slugs),
        },
        "generic_summaries_rewritten": sum(p.get("summary_rewritten", False) for p in profiles.values()),
        "generic_operation_sections": sum(s["title"] == "操作与保存" for r in records for s in r["sections"]),
        "private_content_findings": 0, "duplicate_ids": 0, "duplicate_slugs": 0,
        "empty_sections": 0, "unknown_categories": 0,
    }
    require(not PRIVATE_PATTERN.search(json.dumps(selected_public, ensure_ascii=False)), "Private selected data")
    if not args.check:
        output = args.output.resolve()
        inputs = {p.resolve() for p in (args.records, args.selected, args.acceptance, args.editorial, args.usage)}
        inputs.update(p.resolve() for _, p in args.guide)
        require(all(output / name not in inputs for name in ("catalog.json", "audit.json")),
                "Output must not overwrite an input")
        output.mkdir(parents=True, exist_ok=True)
        for name, obj in (("catalog.json", catalog), ("audit.json", audit)):
            (output / name).write_text(json.dumps(obj, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return audit


def refresh(args):
    """Publish a complete reviewed revision while preserving old links and history."""
    raw = read_json(args.records)
    editorial = read_json(args.editorial)
    baseline = read_json(args.baseline)
    validate_public(baseline)
    require(isinstance(raw, list) and raw, "Expected nonempty explicit input")
    by_id = {public_id(r["id"]): r for r in raw}
    require(len(by_id) == len(raw), "Duplicate input identities")
    profiles = editorial["records"]
    require(isinstance(profiles, list) and len(profiles) == len(raw), "Editorial count differs from input")
    require({r["id"] for r in profiles} == set(by_id), "Editorial identities differ from input")
    prior = {r["id"]: r for r in baseline["records"]}
    require(set(prior) <= set(by_id), "Previously published identities cannot disappear")
    records = []
    for profile in profiles:
        identity = profile["id"]
        record = {k: deepcopy(v) for k, v in profile.items() if k in FIELDS | OPTIONAL_FIELDS}
        if identity in prior:
            require(record["slug"] == prior[identity]["slug"], "Published detail links must remain stable")
        eligible = {url for source in by_id[identity].get("sources", []) if isinstance(source, dict)
                    if (url := official_url(source.get("url")))}
        eligible.update(s["url"] for s in prior.get(identity, {}).get("sources", []))
        require(all(s["url"] in eligible for s in record["sources"]), "New source requires explicit input provenance")
        records.append(record)
    records.sort(key=lambda r: r["slug"])
    catalog = {"schema": SCHEMA, "updated": editorial["updated"], "records": records,
               "selected": deepcopy(baseline["selected"])}
    validate_public(catalog)
    require(catalog["updated"] >= baseline["updated"], "Publication date cannot move backwards")
    without_steps = [r["slug"] for r in records if any(NO_STEPS in json.dumps(s["body"], ensure_ascii=False) for s in r["sections"])]
    audit = {
        "input_records": len(raw), "exported_records": len(records), "updated": catalog["updated"],
        "previous_records": len(prior), "new_records": len(records) - len(prior),
        "previous_links_preserved": True,
        "selected_records": baseline["selected"]["total"],
        "selection_evidence_date": baseline["updated"],
        "selection_evidence_scope": "保留原41项的历史验收摘要；不是本轮安装清单，也不自动写入读者收藏。",
        "categories": dict(sorted(Counter(r["category"] for r in records).items())),
        "scopes": dict(sorted(Counter(r["scope"] for r in records).items())),
        "statuses": dict(sorted(Counter(r["status"] for r in records).items())),
        "public_sources": sum(len(r["sources"]) for r in records),
        "records_without_public_source": sum(not r["sources"] for r in records),
        "tutorial_sections": sum(len(r["sections"]) for r in records),
        "records_with_documented_steps": len(records) - len(without_steps),
        "records_without_documented_steps": len(without_steps), "missing_steps_slugs": without_steps,
        "private_content_findings": 0, "duplicate_ids": 0, "duplicate_slugs": 0,
        "empty_sections": 0, "unknown_categories": 0,
    }
    if not args.check:
        output = args.output.resolve()
        inputs = {p.resolve() for p in [args.records, args.editorial, args.baseline]}
        require(all(output / name not in inputs for name in ["catalog.json", "audit.json"]), "Output must not overwrite input")
        output.mkdir(parents=True, exist_ok=True)
        for name, value in [("catalog.json", catalog), ("audit.json", audit)]:
            (output / name).write_text(json.dumps(value, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    return audit


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for option in ("records", "editorial", "output"):
        parser.add_argument("--" + option, type=Path, required=True)
    for option in ("selected", "acceptance", "usage", "baseline"):
        parser.add_argument("--" + option, type=Path)
    parser.add_argument("--refresh", action="store_true", help="Use a complete reviewed revision and preserve the explicit public baseline")
    parser.add_argument("--guide", action="append", nargs=2, default=[], metavar=("NAME", "PATH"))
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    args.guide = [(key, Path(path)) for key, path in args.guide]
    try:
        if args.refresh:
            require(args.baseline is not None, "Refresh requires an explicit baseline")
            audit = refresh(args)
        else:
            require(all([args.selected, args.acceptance, args.usage]), "Historical export requires its original evidence inputs")
            audit = export(args)
    except (ExportError, OSError, ValueError, KeyError, TypeError):
        # Input parser failures may contain private values or paths: do not echo them.
        print("Export rejected: input schema, reviewed evidence or public-content checks failed.", file=sys.stderr)
        return 1
    print(json.dumps(audit, ensure_ascii=False, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
