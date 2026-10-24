// Plain Node rather than jq: Node is already installed for the release tool, and the pending tags
// stay JSON all the way. The script has no dependencies and needs no install step.
import { appendFileSync } from "node:fs";

const output = process.env.GITHUB_OUTPUT;
if (!output) {
  throw new Error("GITHUB_OUTPUT is not set.");
}

const pending = JSON.parse(process.env.PENDING ?? "[]");
const lines = pending.flatMap((tag) => [
  `${tag.language}-version=${tag.version}`,
  `${tag.language}-tag=${tag.tag}`,
  `${tag.language}-sha=${tag.sha}`,
]);
appendFileSync(output, lines.map((l) => `${l}\n`).join(""));

console.log(
  pending.length === 0
    ? "Nothing to release."
    : pending.map((tag) => `Pending: ${tag.tag} at ${tag.sha}`).join("\n"),
);
