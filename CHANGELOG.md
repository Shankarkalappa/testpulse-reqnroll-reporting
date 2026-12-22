# Changelog

Notable changes to TestPulse.Reqnroll.Reporting are recorded here.

## 1.0.4 — Unreleased

### Added

- Scenario status and text filtering that stays in the Scenarios tab, preserves feature grouping, and updates visible feature counts.
- Inline scenario detail expansion with accessible open and close state controls.
- Public configuration for report title and subtitle, project and execution metadata, logo and footer branding, theme palettes, status and Gherkin colors, typography, step and scenario borders and spacing, and report section visibility.
- Copy and expand controls for JSON and XML payloads.
- Browser print and Save as PDF support for report sections, ordered scenario details, logs, payloads, and image attachments.

### Changed

- Applied a consistent report font and improved text contrast in light and dark themes.
- Added theme-aware borders and spacing to steps and scenarios.
- Kept report branding and section display settings configurable through the public configuration API while retaining default behavior.

### Documentation

- Expanded README setup and configuration guidance, documented the minimal Reqnroll binding assembly configuration, and corrected the architecture overview.
