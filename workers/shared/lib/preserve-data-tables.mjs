/**
 * Keep large data tables that Readability drops from article HTML.
 * Snapshot before Readability mutates the document, then append any table whose
 * row marker is missing from the markdown tables.
 */

const MAX_TABLES = 3;
const MIN_ROWS = 3;
const MIN_COLS = 2;

/**
 * @param {Document} doc
 * @returns {Array<{ html: string, marker: string }>}
 */
export function snapshotDataTables(doc) {
  if (!doc?.querySelectorAll) {
    return [];
  }

  const candidates = [];
  for (const table of doc.querySelectorAll("table")) {
    if (!isDataTable(table)) {
      continue;
    }
    const clone = cleanTableClone(table);
    const marker = tableMarker(clone);
    if (!marker) {
      continue;
    }
    const rows = directRows(table).length;
    const cols = columnCount(table);
    candidates.push({ html: clone.outerHTML, marker, size: rows * cols });
  }

  candidates.sort((a, b) => b.size - a.size);
  return candidates.slice(0, MAX_TABLES).map(({ html, marker }) => ({ html, marker }));
}

/**
 * @param {string} markdown
 * @param {Array<{ html: string, marker: string }>} snapshots
 * @param {{ turndown: (html: string) => string }} turndown
 * @returns {string}
 */
export function restoreMissingDataTables(markdown, snapshots, turndown) {
  if (!markdown || !Array.isArray(snapshots) || snapshots.length === 0 || !turndown) {
    return markdown;
  }

  let out = markdown;
  for (const snapshot of snapshots) {
    if (!snapshot?.marker || tableAlreadyPresent(out, snapshot.marker)) {
      continue;
    }
    const rendered = turndown.turndown(snapshot.html)?.trim();
    if (rendered) {
      out = `${out.trimEnd()}\n\n${rendered}\n`;
    }
  }
  return out;
}

/** @param {string} markdown @param {string} marker */
function tableAlreadyPresent(markdown, marker) {
  return markdown.split("\n").some((line) => line.includes("|") && line.includes(marker));
}

/** @param {Element} table */
function isDataTable(table) {
  if (!table || table.querySelector("table")) {
    return false;
  }
  if (table.closest("nav, footer, [role='navigation'], [role='contentinfo'], .navbox, .vertical-navbox")) {
    return false;
  }

  const className = String(table.className || "");
  if (/\bnavbox\b/i.test(className)) {
    return false;
  }

  const rows = directRows(table);
  if (rows.length < MIN_ROWS) {
    return false;
  }
  const cols = columnCount(table);
  if (cols < MIN_COLS) {
    return false;
  }

  return /\bwikitable\b/i.test(className) || (rows.length >= 8 && cols >= 3);
}

/** @param {Element} table */
function cleanTableClone(table) {
  const clone = table.cloneNode(true);
  for (const node of clone.querySelectorAll("style, script, sup.reference, .mw-editsection, .sr-only")) {
    node.remove();
  }
  return clone;
}

/** @param {Element} table */
function tableMarker(table) {
  const cells = [...table.querySelectorAll("th, td")]
    .map((cell) => (cell.textContent || "").replace(/\s+/g, " ").trim())
    .filter((text) => text.length >= 8 && !text.includes("{") && !text.includes("}"));
  cells.sort((a, b) => b.length - a.length);
  return cells[0] || "";
}

/** @param {Element} table */
function directRows(table) {
  return [...table.querySelectorAll("tr")].filter((row) => row.closest("table") === table);
}

/** @param {Element} table */
function columnCount(table) {
  return Math.max(0, ...directRows(table).map((row) => row.querySelectorAll("th, td").length));
}
