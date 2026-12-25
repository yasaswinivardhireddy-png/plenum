// Dates are always written the same way ("24 Dec, 14:05"), whatever language the browser uses, because the rest of the
// text is English too. They are shown in the time zone of the user.
const time = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit' });
const dateTime = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });

export const formatTime = (at: string | number) => time.format(new Date(at));
export const formatDateTime = (at: string | number) => dateTime.format(new Date(at));

// A no-break space keeps the number and its unit on one line.
export const formatTemperature = (value: number) => `${value.toFixed(1)}\u00a0°C`;
export const formatRange = (low: number, high: number) => `${low.toFixed(1)}–${high.toFixed(1)}\u00a0°C`;
export const formatAirflow = (value: number) => `${Math.round(value)}\u00a0L/s`;
export const formatPercent = (value: number) => `${Math.round(value)}%`;

/** Floors are free text in the API: "3" becomes "Floor 3", but "Ground floor" stays as it is. */
export const formatFloor = (floor: string) => (/^-?\d+$/.test(floor) ? `Floor ${floor}` : floor);
