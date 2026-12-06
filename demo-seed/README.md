# Demo seed photos

Photos for the public read-only demo (README → "Live demo"). The demo event is filled from this folder on
start and **reset to exactly these photos every night** (03:00 IST): other photos and every guest who tried
the demo links are removed.

- **Only royalty-free photos with no real guests or family**, e.g. from [Unsplash](https://unsplash.com/license)
  or [Pexels](https://www.pexels.com/license/) (search "wedding", "haldi", "sangeet"). Photos with clear faces
  make the face search worth trying.
- JPEG, PNG, WebP or HEIC. A sub-folder named like a collection (`Haldi/`, `Wedding/` …) puts its photos in that
  collection; files directly in this folder go to the first collection.
- Keep it small (20–60 photos). The reset refuses to touch an event with more than 200 photos.
- Never committed (see `.gitignore`).

On the server the folder is `/opt/shaadilens/demo-seed` (copy photos with `scp`; see docs/DEPLOY.md).
