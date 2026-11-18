---
name: Heritage Lens
colors:
  surface: '#131315'
  surface-dim: '#131315'
  surface-bright: '#39393b'
  surface-container-lowest: '#0e0e10'
  surface-container-low: '#1c1b1d'
  surface-container: '#201f22'
  surface-container-high: '#2a2a2c'
  surface-container-highest: '#353437'
  on-surface: '#e5e1e4'
  on-surface-variant: '#d8c3ad'
  inverse-surface: '#e5e1e4'
  inverse-on-surface: '#313032'
  outline: '#a08e7a'
  outline-variant: '#534434'
  surface-tint: '#ffb95f'
  primary: '#ffc174'
  on-primary: '#472a00'
  primary-container: '#f59e0b'
  on-primary-container: '#613b00'
  inverse-primary: '#855300'
  secondary: '#fabc4d'
  on-secondary: '#432c00'
  secondary-container: '#bd8718'
  on-secondary-container: '#3a2600'
  tertiary: '#8ed5ff'
  on-tertiary: '#00354a'
  tertiary-container: '#38bdf8'
  on-tertiary-container: '#004965'
  error: '#ffb4ab'
  on-error: '#690005'
  error-container: '#93000a'
  on-error-container: '#ffdad6'
  primary-fixed: '#ffddb8'
  primary-fixed-dim: '#ffb95f'
  on-primary-fixed: '#2a1700'
  on-primary-fixed-variant: '#653e00'
  secondary-fixed: '#ffdead'
  secondary-fixed-dim: '#fabc4d'
  on-secondary-fixed: '#281900'
  on-secondary-fixed-variant: '#604100'
  tertiary-fixed: '#c4e7ff'
  tertiary-fixed-dim: '#7bd0ff'
  on-tertiary-fixed: '#001e2c'
  on-tertiary-fixed-variant: '#004c69'
  background: '#131315'
  on-background: '#e5e1e4'
  surface-variant: '#353437'
typography:
  display:
    fontFamily: Anton
    fontSize: 40px
    fontWeight: '600'
    lineHeight: 48px
    letterSpacing: -0.03em
  headline-lg:
    fontFamily: Anton
    fontSize: 32px
    fontWeight: '600'
    lineHeight: 40px
    letterSpacing: -0.025em
  headline-lg-mobile:
    fontFamily: Anton
    fontSize: 26px
    fontWeight: '600'
    lineHeight: 32px
    letterSpacing: -0.02em
  headline-md:
    fontFamily: Anton
    fontSize: 22px
    fontWeight: '600'
    lineHeight: 28px
    letterSpacing: -0.015em
  headline-sm:
    fontFamily: Anton
    fontSize: 18px
    fontWeight: '500'
    lineHeight: 24px
    letterSpacing: -0.01em
  title-md:
    fontFamily: Anton
    fontSize: 16px
    fontWeight: '500'
    lineHeight: 24px
    letterSpacing: -0.01em
  body-lg:
    fontFamily: JetBrains Mono
    fontSize: 16px
    fontWeight: '400'
    lineHeight: 24px
  body-md:
    fontFamily: JetBrains Mono
    fontSize: 14px
    fontWeight: '400'
    lineHeight: 20px
  body-sm:
    fontFamily: JetBrains Mono
    fontSize: 13px
    fontWeight: '400'
    lineHeight: 18px
  label-md:
    fontFamily: Archivo Narrow
    fontSize: 12px
    fontWeight: '500'
    lineHeight: 16px
    letterSpacing: 0.02em
  label-sm:
    fontFamily: Archivo Narrow
    fontSize: 11px
    fontWeight: '500'
    lineHeight: 14px
    letterSpacing: 0.04em
  code-sm:
    fontFamily: JetBrains Mono
    fontSize: 12px
    fontWeight: '400'
    lineHeight: 16px
rounded:
  sm: 0.5rem
  DEFAULT: 1rem
  md: 1.5rem
  lg: 2rem
  xl: 3rem
  full: 9999px
spacing:
  gutter: 1rem
  margin: 1rem
  margin-tablet: 2rem
  margin-desktop: 3rem
  space-2xs: 0.125rem
  space-xs: 0.25rem
  space-sm: 0.5rem
  space-md: 0.75rem
  space-base: 1rem
  space-lg: 1.5rem
  space-xl: 2rem
  space-2xl: 3rem
---

## Brand & Style
The design system blends high-precision technical minimalism with the warmth of ancient architectural heritage. Drawing inspiration from modern developer-grade interfaces (typified by neutral zinc palettes, crisp borders, and refined hierarchy), it adapts this language for a premium AR monument guide and urban exploration mobile platform.

The target audience includes modern cultural travelers, history enthusiasts, and architectural explorers who demand utilitarian performance, extreme visual clarity under outdoor sunlight, and an uncluttered canvas that lets Augmented Reality viewports and high-resolution spatial models take precedence. The emotional tone evokes reverence, curatorial precision, and quiet technological sophistication.

The visual style is **Modern Technical Minimalism with Heritage Warmth**:
- **Zinc & Obsidian Foundations:** A deep dark-mode framework constructed with layered obsidian surfaces and micro-borders (`1px` with low opacity) rather than heavy drop shadows.
- **Selective Amber Luminescence:** Glowing warm gold/amber accents represent historical significance, active discovery, and AR points-of-interest without visual noise.
- **Architectural Rigor:** Strict layout cadence, sharp typographic hierarchy, and tactical physical metaphors like glass-filtered map layers and bottom sheets.

## Colors
The palette is built upon a zinc/obsidian chromatic hierarchy inspired by contemporary component systems, accented by heritage amber and celestial sky tones for AR elements:

- **Primary (`#F59E0B`)**: Radiant heritage amber. Used for primary CTAs, active AR beacons, interactive historical markers, key metrics, and highlighting current timeline epochs.
- **Secondary (`#E5A93C`)**: Warm antique gold. Deployed for subtle badge borders, verified landmark seals, audio guide playback states, and tertiary interactive states.
- **Tertiary (`#38BDF8`)**: Precision spatial blue. Reserved strictly for real-time wayfinding, AR spatial tracking rings, accuracy indicators, and GPS paths.
- **Neutral System (`#09090B` base)**: Pure zinc scale engineered for OLED screens:
  - `surface-base` (`#09090B`): Canvas background, backdrop behind AR viewports.
  - `surface-subtle` (`#18181B`): Secondary backdrops, list cards, bottom sheets.
  - `surface-elevated` (`#27272A`): Dropdowns, floating toolbars, dialogs, active pill backgrounds.
  - `border-subtle` (`#27272A`): Universal boundary definition across all modules (`1px solid`).
  - `border-strong` (`#3F3F46`): Active focus boundaries, selected tabs, hover/press rings.
  - `text-primary` (`#FAFAFA`): High-contrast, maximum legibility text for outdoor visibility.
  - `text-muted` (`#A1A1AA`): Metadata, timestamps, coordinates, subtitle copy.

## Typography
Typographic discipline prioritizes instant scan-ability, geometric balance, and strict structural density. **Anton** anchors headline and display roles, **JetBrains Mono** drives all body copy and data feeds, and **Archivo Narrow** powers precise labels and badges.

- **Scale & Tracking:** Tight negative tracking on display and headline variants (`-0.03em` to `-0.015em`) ensures large titles remain unified and avoid drifting on high-density OLED screens.
- **Curatorial Descriptions:** `body-lg` and `body-md` maintain a balanced line length (between 45–65 characters) with optimal line heights (`1.5` ratio) for comfortable reading during walking audio tours.
- **Coordinates & Spatial Specs:** Monospaced data (GPS coordinates, altitude, distance to target, construction era dates) utilizes **JetBrains Mono** at `code-sm` to convey technological fidelity.
- **Labels & Badges:** `label-sm` leverages slight positive letter-spacing (`0.04em`) to maintain sharp legibility when rendered in all-caps within status pills and monument categorization tags.

## Layout & Spacing
The layout relies on an 8pt vertical grid combined with strict mobile boundaries engineered for single-handed thumb interactions.

- **Mobile Canvas:** Fixed edge margins of `1rem` (16px) with an interior content column bounded to ensure visual stability. The lower 40% of the mobile viewport is treated as the primary interaction zone for bottom navigation, AR shutter controls, and draggable monument details sheets.
- **Tablet / Split Viewport:** On larger devices or landscape tour views, an adaptive two-pane layout divides spatial AR / Interactive 3D camera feeds (60% width) from curatorial timelines and tour step lists (40% width, fixed side panel).
- **Component Padding Scale:** 
  - Standard cards and list containers utilize `space-base` (16px) internal padding.
  - Interactive pill segments and chip buttons use `space-xs` (4px) vertical and `space-sm` (8px) to `space-md` (12px) horizontal breathing space.
  - Section dividers within bottom sheets preserve a standard gap of `space-lg` (24px).

## Elevation & Depth
In line with modern component design systems, depth is defined primarily through **tonal separation and crisp 1px borders** rather than conventional heavy drop shadows:

- **Surface Layers:**
  - **Level 0 (Canvas/Camera Overlay):** `#09090B` or full transparent viewport with 40% linear black-to-transparent scrim at top and bottom.
  - **Level 1 (Card & Content Blocks):** `#18181B` enclosed with a `1px solid #27272A` stroke.
  - **Level 2 (Floating Overlays, Bottom Sheets, Docked Menus):** `#18181B` combined with `backdrop-filter: blur(16px)` at 85% opacity, framed with `1px solid #3F3F46`.
  - **Level 3 (Popovers, AR Tooltips, Dialogs):** `#27272A` with a micro-glow shadow: `0 8px 32px -4px rgba(0, 0, 0, 0.6)`.
- **The Heritage Glow:** Selected elements, active navigation steps, and key AR targets omit standard shadows in favor of a localized warm radial halo: `box-shadow: 0 0 20px -2px rgba(245, 158, 11, 0.25)`.

## Shapes
The design adopts a highly rounded, pill-forward curvature scale (Level 3):

- **Standard Containers & Cards:** `1rem` for modular metric boxes, audio chapters, and itinerary blocks.
- **Large Overlays & Bottom Sheets:** `2rem` for the top corners of swipeable bottom sheets, dialog modals, and AR visual inspection trays.
- **Pills, Badges & Floating Action Buttons:** Fully rounded / pill shapes (`9999px`) for segmented tab triggers, category filter tags, search input fields, and dynamic AR point tags to ensure swift touch targeting and visual contrast against structural grid cards.

## Components

### Buttons
- **Primary:** Background `primary_color_hex` (`#F59E0B`), text `#09090B`, weight `500`, height `40px` (or `48px` for primary tour start triggers). On hover/active, slight brightness filter with `0 0 16px rgba(245, 158, 11, 0.3)`.
- **Secondary / Outline:** Background `transparent`, border `1px solid #27272A`, text `text-primary` (`#FAFAFA`). Hover/pressed: background `#27272A`, border `#3F3F46`.
- **Ghost:** Background `transparent`, text `text-muted` (`#A1A1AA`), transitioning to `#FAFAFA` and background `#18181B` on interaction.

### Segmented Controls
- A dark background container (`#18181B`) with `1px solid #27272A` border and `4px` interior padding.
- Segment items use `label-md`, text `#A1A1AA`, transition smoothly on change. Active segment pops with background `#27272A`, text `#FAFAFA`, border `1px solid #3F3F46`, and subtle soft shadow.

### Badge Pills & Epoch Tags
- Height `22px` to `26px`, padding `0 10px`, fully rounded (`rounded-full`).
- Architectural Era Pill: `#18181B` surface, `1px solid #E5A93C` border at 40% opacity, gold text (`#E5A93C`), font `label-sm`.
- Status Indicator: Circle dot `6px` with `#10B981` (Live/Open) or `#F59E0B` (Tour in Progress).

### Sleek Modal Bottom Sheets
- Fixed sheet anchored to the lower viewport with draggable grab handle (`36px x 4px`, `#3F3F46`, rounded-full, centered `8px` from top).
- Background `#18181B` with `backdrop-filter: blur(24px)` and `1px solid #27272A` border on top and side edges.
- Supports three snap points: Collapsed (peek at 15% showing audio player or current monument title), Half (50% showing tour stops), and Expanded (90% full architectural treatise & archival imagery).

### Range Sliders (Timeline & Reconstruction scrubber)
- **Track:** Height `4px`, background `#27272A`, rounded-full.
- **Filled Progress:** Height `4px`, background `linear-gradient(90deg, #E5A93C, #F59E0B)`.
- **Thumb:** `18px x 18px` circle, background `#FAFAFA`, border `2px solid #F59E0B`, shadow `0 0 10px rgba(245, 158, 11, 0.4)`.

### Cards & Monument Tiles
- Background `#18181B`, border `1px solid #27272A`. Inner image previews use a subtle dark gradient vignette to keep overlays legible.
- Header row combines monument name (`title-md`), distance tag, and an icon action button (`ghost`, `32px x 32px`).

### Input Fields (Search & Spatial Coordinates)
- Background `#18181B`, border `1px solid #27272A`, corner radius `1rem`.
- Text `#FAFAFA`, placeholder `#71717A`.
- Active focus state: border-color `#F59E0B` with subtle amber ring (`0 0 0 1px #F59E0B`). Prefix and suffix icons rendered in `#71717A` at `16px`.