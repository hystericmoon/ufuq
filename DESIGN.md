# Ufuq — Design System (`Optical Glass & Telemetry`)

Single source of truth for **macOS (SwiftUI/AppKit)** and **Windows (WinUI 3)**.
Synthesized from *Transitions.dev*, *Libraries.dev*, *Liquid Glass UI*, *Dinggao*, and *UI Stacks* — calm, monochrome-first precision with optical glass depth and zero distracting rainbow effects.

---

## 1. Visual Philosophy
1. **Achromatic structural discipline:** 95% of the interface is pure obsidian + crisp white ink. Depth comes from closely spaced tonal surface steps and `1px` specular hairlines, not heavy drop shadows or saturated gradients.
2. **Optical glass on the outer shell:** Native Liquid Glass (macOS 26), dark vibrancy material (macOS 14–15), or deep smoked frosted bezel (Windows) with a bright top-to-bottom specular catch-light (`1px`) so the floating notch feels physically carved from glass.
3. **Surgical semantic accents (no rainbow):** Color is withheld for meaning:
   - Active accent (default Emerald `#4FD1A5`) for next prayer & primary state highlights.
   - Provider identity: Claude `#D97757`, Codex `#E5E5EA`, Antigravity `#6E9BFF`.
   - Status: Warning `#FFB340`, Critical `#FF6B5E`.
   - Active states (running agent, voice recording, urgent peek) use a **calm single-tone accent hairline** + **4-dot matrix working glyph** — never spinning rainbow gradients.
4. **Fluid state continuity:** Content swaps use smooth opacity/scale/numeric roll transitions (`.contentTransition(.numericText())` on macOS, opacity+translate on Windows). All pressable controls react on pointer-down (`scale 0.97`). Zero idle animations (strict `v0.9.2` CPU/battery discipline).

---

## 2. Color & Material Tokens

| Token | Hex / Value | Usage |
| --- | --- | --- |
| `notch.bg` | `#000000` | Resting collapsed notch, camera mask, solid fallback |
| `surface.shell` | `#0B0B0E` | Outer expanded shell tint / Windows smoked glass fill |
| `surface.card` | `#141417` | Solid-mode tile fill & utility window cards |
| `surface.control` | `#1C1C20` | Recessed pills, segmented controls, secondary buttons |
| `surface.track` | `#2A2A30` | Solid-mode progress tracks |
| `fill.tile` | `rgba(255,255,255, 0.055)` | Glass-mode Bento tile base (stepped double-bezel) |
| `fill.tileHover` | `rgba(255,255,255, 0.088)` | Bento tile hover state |
| `fill.track` | `rgba(255,255,255, 0.14)` | Glass-mode progress/ring tracks |
| `fill.pill` | `rgba(255,255,255, 0.10)` | Top strip & inline recessed pills |
| `fill.glassTint` | `rgba(0,0,0, 0.45)` | Tint laid under macOS Liquid Glass |
| `border.hairline` | `rgba(255,255,255, 0.10)` | Standard 1px tile / card hairline |
| `border.hairlineHover` | `rgba(255,255,255, 0.19)` | Hovered tile / active pill border |
| `border.specularTop` | `rgba(255,255,255, 0.24)` | Outer shell top-edge catch-light |
| `border.tileSpecularTop` | `rgba(255,255,255, 0.11)` | Subtle top rim on Bento tiles |
| `text.primary` | `#FFFFFF` | Headings, active values, primary ink |
| `text.secondary` | `#A1A1A6` | Subtitles, secondary readouts, labels |
| `text.muted` | `#8E8E93` | Micro-metadata, inactive icons, kbd text |

### Shared 5 Accent Presets (macOS & Windows Identical)
- **Emerald:** `#4FD1A5` *(default)*
- **Sky:** `#6E9BFF`
- **Amber:** `#FFB340`
- **Coral:** `#D97757`
- **Indigo:** `#9B8CFF`

---

## 3. Geometry & Concentric Squircle Radii (Unified Mac & Windows)

| Shape Style | Collapsed | Peek / HUD | Expanded Shell | Bento Squircle (`max(12, expanded - 16)`) | Floating Card |
| --- | --- | --- | --- | --- | --- |
| **Standard** *(default)* | `16` | `26` | `38` | `22` *(continuous squircle)* | `24` |
| **Soft pill** | `20` | `30` | `44` | `28` *(continuous squircle)* | `28` |
| **Crisp** | `10` | `18` | `28` | `12` | `16` |

- Bento grid: `padding 16`, `gap 12`, `tilePadding 16`, `rowHeight 132`, `smallWidth 168`, `earRadius 10`.
- Icon squircle badges: `32×32` (`cornerRadius: 12`) in Peeks & utility headers.
- Pills & primary action CTAs: full capsule (`9999`), high-contrast `#FFFFFF` fill with `#000000` text for primary monochrome actions (or accent fill for confirm/done).

---

## 4. Typography
- **Font family:**
  - **macOS:** `SF Pro Rounded` for display countdowns, titles, ring values, and uppercase tile labels + `SF Pro` for body copy + `SF Mono` for micro-telemetry.
  - **Windows:** `Segoe UI Variable Display` for display countdowns/numbers + `Segoe UI Variable Text` for body copy + `Cascadia Mono` for micro-telemetry.
- **Scale:** `14pt` collapsed wings, `11.5pt` bold tracked (`+0.75pt`) tile headers, `13.5pt` values, `12.5pt` captions, `11pt` mono metadata, `36–48pt` display countdowns with tight negative tracking (`-1.2pt`).
- **Tabular numerals:** Mandatory on every countdown, percentage, clock, timer, and system metric (`.monospacedDigit()` on macOS, `Typography.NumeralAlignment="Tabular"` on Windows).

---

## 5. Motion & Micro-Interactions
- **Body physics:** Keep Ufuq's signature black-jelly springs (`docs/motion.md`) on the outer shell.
- **Tactile press:** All interactive tiles/buttons respond instantly on press (`scale 0.97`, `110ms` ease-out).
- **State transitions:** Numeric roll (`.contentTransition(.numericText())`) for live countdowns/percentages; subtle blur+opacity cross-fade when rotating wing activities or swapping notch states.
- **4-dot matrix working glyph:** Appears only when an AI agent is actively running (zero idle animation when nothing runs; static dots under Reduce Motion).
- **Accessibility:** Full `Reduce Motion` (cross-fades only, no pulses/jiggles/springs), `Reduce Transparency` (solid `#000000` / `#141417`), and `Increase Contrast` (`1px` defined borders).
