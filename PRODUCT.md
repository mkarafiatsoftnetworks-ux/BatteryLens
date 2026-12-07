# Product

<!-- impeccable:product-schema 1 -->

## Platform

windows

## Stack

Existing codebase: C# WPF on .NET 10, built-in Fluent theme, published self-contained for win-x64 as a portable ZIP. Not a web app; Impeccable's web detector does not apply.

## Users

Repair technicians at a bench, checking customers' Windows laptops and confirming replacement battery packs (for example the keyboard-base pack of a Surface Book 3). They need a pack's identity (model, serial, manufacturer, design capacity) and condition (health, wear, cycle count) fast, and they copy values into tickets.

## Product Purpose

BatteryLens is an open-source viewer for every internal battery Windows exposes. Open it, pick a battery, read identity, health, capacity and live readings in one place. Success: a tech answers "which pack is this and how worn is it?" within seconds, then closes the app.

## Positioning

Same quick workflow and density as NirSoft BatteryInfoView, but laptops with several internal batteries are first-class (each pack a separate, labelled entry, kept apart even with identical model names), and it uses only documented Windows battery interfaces.

## Operating Context

- Typical session: open, read, copy, close. The first screen must answer the question without scrolling or extra clicks.
- Runs from an extracted folder on the customer's machine, without admin rights.
- Batteries can be attached and detached while the app runs (Surface Book 3 base).

## Capabilities and Constraints

- Fields: identity, condition (health = full-charge ÷ design × 100, wear, cycle count, capacities), live readings, estimates and thresholds.
- Missing readings show "Unavailable"; real zero is preserved; calculated estimates are labelled as estimates.
- Overall Windows charge is shown separately from per-battery figures.
- Copy one value or all details as plain text, labelled with the battery.
- Simulated data source with scenarios, always flagged as simulated.
- English only.

## Brand Commitments

- The name BatteryLens is fixed. Icon and visual look may change.
- Visual direction chosen by the owner (2026-12-07): dark theme in the Nord palette ("Nord Slate"), Swiss-grid layout, flat frosted panels with no gradients.

## Evidence on Hand

- No real-battery readings have been captured yet (development PC has no battery). Screenshots use simulated data and must stay labelled as such.
- No users, testimonials or benchmarks exist; do not invent them.

## Product Principles

- Answer the bench question first: identity and condition before live detail.
- Density over decoration: every pixel should carry a reading or help find one.
- Never guess: unavailable is shown as unavailable, estimates as estimates, simulated as simulated.
- Several batteries are normal, not an edge case.

## Accessibility & Inclusion

Colour cues are always paired with text; full keyboard navigation with visible focus; follows Windows light/dark and display scaling.
