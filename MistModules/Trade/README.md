# Trade

Author: AAmistAI

Four modes: Pack browser, Turn-in browser, Cargo, Pack prices. Searches use one virtualized scrolling list with 500-row batches. Item icons use the existing host icon loader.

## Source of rules

Inspected `E:\_Mist_Server\Mist-Server-code\test-code` at revision `d279b035734d67a0eb4aaa0f3f3d4fe824c94bef` on 2026-10-14. The primary source is `AAEmu.Game/Core/Managers/World/SpecialtyManager.cs`.

- Pack base: money refund + floor(bundle profit * bundle ratio / 1000).
- Turn-in payout: base * displayed demand percent / 100 * freshness reward rate / 1000 * event multiplier. Mail interest is applied before final rounding. Money amounts round away from zero.
- NPC reward item 0 means gold. Other reward items convert the money-equivalent payout using `tradegoods_coin_per_gold_ratio`, then split the resulting currency between seller and crafter when sharing is enabled.
- Freshness selects the first inclusive time threshold, or the last row after all thresholds. A positive freshness seller-share override replaces the configured share.
- Cargo purchase uses refund + profit * ratio / 1000, multiplied by the stock price index, charge and event multiplier. It preserves server float arithmetic and half-up rounding. Stock thresholds are inclusive; the one negative-stock row is the fallback.
- Cargo production takes the minimum complete batch count across all supply tags and remaining cargo capacity. Every batch consumes each tag's requirement and produces `tradegoods.count` cargo. Partial batches remain queued.

## Tables

`items`, `icons`, `localized_texts`, `crafts`, `craft_products`, `craft_materials`, `item_prices`, `item_backpacks`, `freshness_group_items`, `specialty_npcs`, `specialty_bundle_items`, `npcs`, `zone_groups`, `tradegoods`, `tradegood_categories`, `tradegood_materials`, `tradegood_priceindices`, `tags`, `tagged_items`, `content_configs`, `enum_content_configs`.

`specialties` is a subscription route catalog in the server, not a distance price matrix. Actual acceptance uses the NPC's specialty bundle. Zone 0 needs a spawn location to resolve the destination. Cargo vendor category is resolved from its spawn zone's faction chat region (2, 3, 4 map to categories 1, 2, 4).

## Editing and scenarios

Cargo production rules save output count, profit, price ratio, and supply tag IDs/counts in an atomic transaction against the tool's game database. Supply rows can be added and removed. Saves validate tags, positive requirements and overlapping supply within a category. Original snapshots reject stale writes, including restored drafts. Existing row text/icon metadata is retained. Unsaved drafts are included in workspace state and closing or changing selection prompts before discarding them.

Available supply, demand, cargo stock, pack age, interest, event multiplier and the profit-sharing switch are scenario inputs. They do not change runtime market state or server configuration. Saved database edits must go through the existing export/deployment workflow to affect the server. Stock price-index/charge rows are displayed for inspection; they are not edited by this module.

Exact spawn coordinates, travel time, labor costs and material gold costs are not included in profit calculations. The map is not needed for the payout formula. Runtime eligibility checks (NPC interaction range, required skills and character requirements) still apply on the server.
