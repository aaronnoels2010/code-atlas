// Ordinal (UTF-16 code unit) comparison, locale independent.
export const cmp = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
