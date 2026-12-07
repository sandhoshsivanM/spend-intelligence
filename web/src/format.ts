const rupees = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'INR', maximumFractionDigits: 0 });
const compact = new Intl.NumberFormat('en-IN', { notation: 'compact', maximumFractionDigits: 1 });
const shortDate = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short', timeZone: 'UTC' });
const longDate = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' });

// Dates arrive as yyyy-MM-dd with no time zone; reading them as UTC keeps the day from shifting.
const utc = (isoDay: string) => new Date(`${isoDay}T00:00:00Z`);

export const inr = (value: number) => rupees.format(value);
export const compactInr = (value: number) => (value === 0 ? '0' : `₹${compact.format(value)}`);
export const dayMonth = (isoDay: string) => shortDate.format(utc(isoDay));
export const fullDate = (isoDay: string) => longDate.format(utc(isoDay));
export const percent = (ratio: number, digits = 0) => `${(ratio * 100).toFixed(digits)}%`;
