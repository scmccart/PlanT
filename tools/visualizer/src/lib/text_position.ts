/**
 * The string index of a 1-based line and column. The loader counts columns in Unicode code points,
 * while a text field's selection counts UTF-16 units.
 */
export function indexAt(text: string, line: number, column: number): number {
  const lines = text.split("\n");
  const before = lines.slice(0, line - 1).reduce((length, each) => length + each.length + 1, 0);
  const prefix = [...(lines[line - 1] ?? "")].slice(0, column - 1).join("");
  return Math.min(before + prefix.length, text.length);
}
