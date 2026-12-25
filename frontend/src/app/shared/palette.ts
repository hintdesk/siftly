const palettes = [
  'from-indigo-500 to-violet-600',
  'from-sky-500 to-blue-600',
  'from-emerald-500 to-teal-600',
  'from-amber-500 to-orange-600',
  'from-rose-500 to-pink-600',
  'from-fuchsia-500 to-purple-600',
];

const accents = [
  { dot: 'bg-indigo-500', bar: 'bg-indigo-500', soft: 'bg-indigo-50 text-indigo-700' },
  { dot: 'bg-sky-500', bar: 'bg-sky-500', soft: 'bg-sky-50 text-sky-700' },
  { dot: 'bg-emerald-500', bar: 'bg-emerald-500', soft: 'bg-emerald-50 text-emerald-700' },
  { dot: 'bg-amber-500', bar: 'bg-amber-500', soft: 'bg-amber-50 text-amber-700' },
  { dot: 'bg-rose-500', bar: 'bg-rose-500', soft: 'bg-rose-50 text-rose-700' },
  { dot: 'bg-violet-500', bar: 'bg-violet-500', soft: 'bg-violet-50 text-violet-700' },
];

function hash(value: string): number {
  let result = 0;
  for (const character of value) result = (result * 31 + character.codePointAt(0)!) >>> 0;
  return result;
}

export function avatarGradient(seed: string): string {
  return palettes[hash(seed) % palettes.length];
}

export function initialOf(name: string): string {
  return name.trim().charAt(0).toUpperCase() || '?';
}

export function accentAt(index: number) {
  return accents[index % accents.length];
}
