function isoDate(date: Date): string {
  const month = String(date.getMonth() + 1).padStart(2, '0');
  const day = String(date.getDate()).padStart(2, '0');
  return `${date.getFullYear()}-${month}-${day}`;
}

export function todayIsoDate(): string {
  return isoDate(new Date());
}

export function defaultSyncFromDate(): string {
  const date = new Date();
  date.setDate(date.getDate() - 7);
  return isoDate(date);
}

export const syncFromDateHint = 'Initial sync and Resync all import emails received on or after this date.';
