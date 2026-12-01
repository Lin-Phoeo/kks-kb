# Public guide design and evidence

The user asked for a complete readable plugin/tool catalogue on GitHub Pages for Bilibili followers, prioritizing Studio while retaining other categories. This is a static publication independent of the FastAPI application and does not deploy to the previous cloud server.

The design uses a quiet illustrated-reference layout: a deep blue masthead, warm reading surface, category navigation, descriptive list rows and separate article pages. Mobile navigation and filters collapse, while instructions keep readable type and line length. Search/filter state lives in the URL; optional bookmarks and theme live only in the reader's browser.

References read on 2026-12-01:

- [StyleKit styles](https://www.stylekit.top/zh/styles): editorial/document patterns and consistent hierarchy. Read available text from the style index, not every individual style.
- [MotionSites style index](https://motionsites.org/style): category-first discovery. The first 6,500 characters were retrieved; this was not a full catalogue audit.
- [UI Design Daily](https://uidesigndaily.com/): tags and browsing structure. The first 6,500 characters were retrieved.
- [GitHub Pages documentation](https://docs.github.com/en/pages/getting-started-with-github-pages/what-is-github-pages): static HTML/CSS/JavaScript project hosting.

The referenced sites are inspiration, not design or factual authorities. The interface does not copy their templates or assets. Awwwards and Dribbble were user-supplied leads, not inspected evidence in this implementation. Product and token decisions are recorded under `site/`.

Public data is an explicit projection. Community conversations, attachment archives, member metadata, private machine paths and raw logs are excluded. Original author links are retained when available. The full directory count and the smaller selected/verified sets remain separate denominators.
