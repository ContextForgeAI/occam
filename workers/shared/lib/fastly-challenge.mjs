/**
 * Vendor-marker detection for Fastly Client Challenge JS interstitials.
 *
 * Raw HTML only (both markers required, case-insensitive) on the HTTP path so
 * ordinary articles mentioning Fastly or client challenges are never false-flagged.
 * On the browser path, ONLY run the DOM check post-wait so the challenge script
 * has a chance to execute and reload to real content.
 */

/**
 * @param {string | null | undefined} html
 * @returns {boolean}
 */
export function isFastlyClientChallengeHtml(html) {
  if (typeof html !== "string" || html.length === 0) {
    return false;
  }
  const lower = html.toLowerCase();
  return lower.includes("/_fs-ch-") && lower.includes("<title>client challenge</title>");
}

/**
 * Post-wait browser DOM probe decision: if the page is STILL on the Fastly Client
 * Challenge interstitial after navigation/settle, classify it as captcha_or_challenge
 * and never return its error alert text as content.
 *
 * @param {{ title?: string, hasFastlyChallengeScript?: boolean } | null | undefined} probe
 * @returns {boolean}
 */
export function isFastlyClientChallengeDom(probe) {
  if (!probe) {
    return false;
  }
  const title = (probe.title ?? "").trim().toLowerCase();
  return title === "client challenge" || Boolean(probe.hasFastlyChallengeScript);
}
