// The ONE place that serializes the answer. Repo text can hold lone UTF-16 surrogates (a string literal "\ud800"), and
// JSON.stringify writes them as the escape \ud800, which a strict UTF-8 JSON reader refuses. Cleaning field by field
// missed a field once, so this pass works on the final text: it sees every string value and every object key.
// Tokens: an escape pair of a valid surrogate pair (kept), a lone surrogate escape (becomes U+FFFD), any other escape
// (kept as it is, so an escaped backslash followed by "ud800" is never mistaken for a surrogate escape).
const ESCAPE = /\\(?:u([dD][89abAB][0-9a-fA-F]{2})\\u([dD][c-fC-F][0-9a-fA-F]{2})|u[dD][89a-fA-F][0-9a-fA-F]{2}|[^])/g;

export function writeAnswer(answer) {
  const text = JSON.stringify(answer);
  if (!/\\u[dD][89a-fA-F]/.test(text)) return text;
  // Only the 6-character lone form is replaced: other escapes (\n, \u0000, \\) have a different length.
  return text.replace(ESCAPE, (m, hi) => (hi === undefined && m.length === 6 ? "\ufffd" : m));
}
