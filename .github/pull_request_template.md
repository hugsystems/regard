## What and why

<!-- One or two sentences. Link the issue if there is one. -->

## How I tested it

<!-- Tests added or changed, and what you tried by hand. Use demo data only. -->

## Checklist

- [ ] `pwsh tools/test-all.ps1 -Locked` is green (0 warnings)
- [ ] Logic is in `Regard.Core`; a window action has the same function on the command line (`GuiActions`, `docs/parity.md`)
- [ ] Text a user sees is in the resource files, in English and German (du-form); no new literals in code
- [ ] No customer data, real names or real addresses (demo data only: `example.com`, phone numbers with `555`)
- [ ] New package? Licence checked and added to `THIRD-PARTY-NOTICES.md`
- [ ] Schema change? New migration appended (existing ones never edited) with a test from the old fixture
