# Japr brand

Everything here is generated from one file, [`tools/brand/build.py`](../../tools/brand/build.py). Change the geometry
or colours there, then run:

```powershell
pip install resvg-py pillow
python tools/brand/build.py
```

It rewrites these files and the Windows app icons (`apps/windows/src/Japr/Assets/app.ico` and `logo.png`).

| File | Use it for |
| --- | --- |
| `japr-icon.svg`, `japr-icon-512.png` | App icon, avatars, favicons |
| `japr-mark.svg` | The glyph alone; it takes the surrounding text colour (`currentColor`) |
| `japr-logo-light.svg` / `japr-logo-dark.svg` | Icon with the wordmark, on light or dark backgrounds |
| `japr-wordmark-light.svg` / `japr-wordmark-dark.svg` | The name on its own |
| `japr-social.png` | GitHub social preview (1280 × 640) |

## The idea

A lowercase **j** whose dot is a voice wave: speech above, written text below. *Japr* comes from the Sanskrit word
*Japa* (*japam* in Telugu), softly repeating something under your breath. The wordmark is a custom monoline drawing, not a font, so it has no font license.

At 16–24 px the icon drops the wave and shows a plain dot, so it stays sharp in the tray and taskbar.

## Colours

| Name | Hex | Use |
| --- | --- | --- |
| Saffron | `#FFB23F` | Gradient start |
| Ember | `#FF6A3D` | Gradient middle, highlights |
| Rose | `#E8366F` | Gradient end |
| Ink | `#17151C` | Text on light, dark backgrounds |
| Paper | `#F7F4EF` | Text on dark, light backgrounds |
| Accent (light UI) | `#C2410C` | Buttons and links on light backgrounds (5.2:1 on white) |
| Accent (dark UI) | `#FF8A5C` | Buttons and links on dark backgrounds |

## Using the name and logo

The code is Apache-2.0, and the license does not grant rights to the name or logo (section 6). You're welcome to use them to
refer to this project, for example in articles, talks or "works with Japr". Please don't use them for a fork or another
product in a way that suggests it is this project or endorsed by it. Rename your fork instead.

Please don't stretch, recolour, rotate or add effects to the icon. Leave clear space around it of at least a quarter of
its width.
