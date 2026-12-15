# Versioned V3 docs

Serve the existing site root with `python -m http.server 8080 --directory docs-site`, then open `/v3/` or `/v3/en/`. The new files reuse the V2 logo only; the V2 pages and workflow are unchanged.

Before publishing stable V3, replace draft notices and preview links in both locales with the verified stable version; pin the GitHub source links to the stable tag and recheck all assets. Publish the `v3/` subtree alongside the existing site as a separate, approved Pages change. Do not replace the root V2 pages or deploy the complete development checkout to the live V2 site.
