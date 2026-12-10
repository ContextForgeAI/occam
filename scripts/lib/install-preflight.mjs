#!/usr/bin/env node
/**
 * Shared prerequisite checks for install.sh / install.ps1 / verify-install.mjs.
 * Exit 0 on success; stderr + exit 1 on failure.
 */
import { execSync } from "node:child_process";

const MIN_NODE_VERSION = "20.18.1";
const MIN_NODE_PARTS = [20, 18, 1];
const MIN_DOTNET_MAJOR = 10;

function fail(message) {
  console.error(`error: ${message}`);
  process.exit(1);
}

function isAtLeast(version, minParts) {
  const clean = String(version ?? "").trim().replace(/^v/i, "").split(/[-+\s]/, 1)[0];
  const parts = clean.split(".").map((p) => Number.parseInt(p, 10));
  if (parts.length < 2 || parts.some((n) => !Number.isFinite(n) || n < 0)) {
    return false;
  }
  const [maj, min, pat = 0] = parts;
  if (maj !== minParts[0]) return maj > minParts[0];
  if (min !== minParts[1]) return min > minParts[1];
  return pat >= minParts[2];
}

function checkNode() {
  let version;
  try {
    version = process.versions.node;
  } catch {
    fail("node not available");
  }
  if (!isAtLeast(version, MIN_NODE_PARTS)) {
    fail(`Node.js ${MIN_NODE_VERSION}+ required (found ${version})`);
  }
  console.log(`node: ${version}`);
}

function checkDotnet() {
  let version;
  try {
    version = execSync("dotnet --version", { encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] }).trim();
  } catch {
    fail(".NET SDK not found on PATH");
  }
  const major = Number.parseInt(version.split(".")[0], 10);
  if (!Number.isFinite(major) || major < MIN_DOTNET_MAJOR) {
    fail(`.NET SDK ${MIN_DOTNET_MAJOR}+ required (found ${version})`);
  }
  console.log(`dotnet: ${version}`);
}

function checkGit() {
  try {
    const version = execSync("git --version", { encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] }).trim();
    console.log(version);
  } catch {
    fail("git not found on PATH");
  }
}

function checkRelease() {
  checkNode();
}

function main() {
  const only = process.argv[2];
  if (!only || only === "all") {
    checkGit();
    checkNode();
    checkDotnet();
    return;
  }
  if (only === "release") {
    checkRelease();
    return;
  }
  if (only === "node") {
    checkNode();
    return;
  }
  if (only === "dotnet") {
    checkDotnet();
    return;
  }
  if (only === "git") {
    checkGit();
    return;
  }
  fail(`unknown check: ${only} (use all|release|git|node|dotnet)`);
}

main();
