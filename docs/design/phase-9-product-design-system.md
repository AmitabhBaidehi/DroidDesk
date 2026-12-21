# DroidDesk Phase 9 — Unified Product Design System (Vibrant Aurora)

**Date**: 2026-12-20  
**Direction**: **Premium Tech + Vibrant Aurora** (inspired by modern SaaS dashboards, fintech apps, and contemporary Windows 11 Fluent—never generic Material 3 defaults or gaming RGB).  
**Platforms**: Android (Kotlin + Jetpack Compose) & Windows Desktop Companion (WPF).

---

## 1. Color Tokens (Light & Dark Themes)

### Brand & Aurora Accents
| Token | Light Theme | Dark Theme | Usage |
| :--- | :--- | :--- | :--- |
| `Primary` (Cobalt) | `#2563EB` | `#3B82F6` | Primary CTAs, active nav, focus rings |
| `Secondary` (Violet) | `#7C3AED` | `#8B5CF6` | Secondary accents, hero gradients |
| `Highlight` (Cyan) | `#06B6D4` | `#22D3EE` | Live telemetry highlights, active badges |
| `Success` (Emerald) | `#10B981` | `#34D399` | Online status, healthy metrics, pairing approved |
| `Warning` (Amber) | `#F59E0B` | `#FBBF24` | Awaiting approval, reconnecting, elevated load |
| `Error` (Rose) | `#EF4444` | `#F87171` | Offline, auth failure, destructive power actions |

### Surface Hierarchy
| Surface Level | Light Theme | Dark Theme | Usage |
| :--- | :--- | :--- | :--- |
| `Background` | `#F3F5FC` (Soft lavender-blue tint) | `#090D16` (Deep midnight) | App canvas |
| `Surface1` | `#FFFFFF` | `#111827` | Primary cards, sidebars |
| `Surface2` | `#EEF2FF` | `#1E293B` | Elevated panels, metric tiles |
| `Outline` | `#E2E8F0` | `#2A364F` | Subtle 1dp/1px borders |
| `TextPrimary` | `#0F172A` | `#F8FAFC` | Headings, primary values |
| `TextSecondary` | `#475569` | `#94A3B8` | Subtitles, metadata |

---

## 2. Gradient Definitions (Selective Use Only)
- **Aurora Hero Gradient (Workstation Hero Card / Onboarding Hero)**:
  - Light: `135deg`, `#2563EB` → `#7C3AED` → `#06B6D4` (with crisp white text).
  - Dark: `135deg`, `#1E3A8A` → `#5B21B6` → `#0E7490` (controlled lighting, never neon).
- **Metric Accent Tints**: Subtle 8%–12% opacity radial/linear tints behind CPU (Cobalt), RAM (Violet), and Disk (Cyan) cards.

---

## 3. Signature DroidDesk Components
1. **Workstation Hero Card**: Aurora gradient header, live Emerald/Amber/Rose status pill, OS/agent badge, primary `Connect` CTA.
2. **Colorful Metric Cards**: CPU (Cobalt), RAM (Violet), Disk (Cyan) with circular/linear progress rings and percentage readouts.
3. **Action Tiles**: Distinct visual identities for Remote Desktop (Cobalt), Files (Cyan), Commands (Violet), Power (Rose/Amber).
4. **Animated Connection Status & Pairing Progress**: Smooth pulse on `Connecting`/`AwaitingApproval`; restrained transitions.
5. **Premium Empty States & Loading Skeletons**: Tinted icon container + clear CTA; shimmer/tonal placeholders.

---

## 4. Design Do's and Don'ts
- **Do**: Layer `Background` → `Surface1` → `Surface2` with subtle borders/shadows; reserve gradients for hero surfaces.
- **Don't**: Use pure `#000000` black in Dark theme, pure `#FFFFFF` everywhere in Light theme, gaming RGB neon, or decorative `onClick = {}` buttons.
