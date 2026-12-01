---
name: KKS Studio 资料库
description: A readable catalogue and field guide for Studio creators
colors:
  primary: "#294fa3"
  masthead: "#173047"
  canvas: "#f6f5f0"
  surface: "#ffffff"
  ink: "#1a2f43"
  secondary: "#526274"
  line: "#d4dbe1"
typography:
  body:
    fontFamily: "system-ui, PingFang SC, Microsoft YaHei, sans-serif"
    fontSize: "16px"
    lineHeight: 1.7
  reading:
    fontSize: "17px"
    lineHeight: 1.85
rounded:
  controls: "6px"
  groups: "10px"
spacing:
  small: "8px"
  medium: "16px"
  section: "32px"
---

# Public guide design

## Direction

Read mode. An illustrated reference handbook for Studio creators: a deep-blue masthead, warm paper ground, clear index entries and a quiet reading column. The audience moves between a phone, the site and Studio. The catalogue is a tool for choosing and learning, not a promotional landing page.

Grounded directions considered: a typeset reference book; a camera manual; an animation production notebook; a library catalogue; an illustrated field guide; a museum collection index; a practical magazine. The fifth direction carries the content as a field guide. Online challenger service was unavailable; selection proceeded from product facts and the user's autonomy instruction, without a simulated approval.

## Tokens

- Canvas `#f6f5f0`, content `#ffffff`, soft surface `#edf0f3`.
- Ink `#1a2f43`, secondary `#526274`, line `#d4dbe1`.
- Masthead `#173047`; primary action `#294fa3`; muted editorial accent `#a34b32`.
- Chinese UI and reading: system sans with PingFang SC, Microsoft YaHei fallback. No external font dependency.
- Body 16px, reading 17px/1.85, secondary 14px minimum; metadata never below 13px.
- Desktop content 1180px; article prose max 740px. 8/12/16/24/32/48/64 spacing.
- Corner radius 6px controls, 10px content groups. Borders are subtle, no decorated card nesting.

## Structure

Homepage: name and purpose, search, useful starting routes, recently verified tools and one real rendering comparison. Full catalogue: sticky category rail on desktop, collapsible filter on mobile, readable rows with purpose, applicable scope and evidence status. Plugin page: title and short summary, clear jump links, numbered use instructions where order matters, prerequisites, compatibility cautions, original author links, related tools. Progress page: recent changes and bounded selected-set counts, never imply all catalogue records were tested.

## Interaction

Native links for navigation; each plugin has a real HTML deep link. URL parameters preserve filters/search, including browser back. Search is immediate and tolerant of case and punctuation; clear filters and empty results give a route back. Cards and rows never require JavaScript to navigate. Optional local bookmarks have error-safe storage. Keyboard focus is visible; menu and filters expose expanded state. Reduced motion uses no transitions. A quiet theme toggle serves late-night reading.

Progress uses chronological rows, date precision, expandable work/verification details and links to public results. Phase and status filters never replace the complete static record. The user-requested announcement uses native dialog, visible close and continue controls, a trapped keyboard focus and one-version dismissal memory. New results are announced once, with a navigation bell to reopen them. On mobile the actions stack and the dialog scrolls within the viewport.

## References

StyleKit's editorial/document patterns and component consistency; MotionSites' category-first discovery; UI Design Daily's searchable tag inventory. These references informed hierarchy, not copied layouts or assets. All user-facing facts come from the reviewed catalogue.
