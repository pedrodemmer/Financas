import { Component, input } from '@angular/core';

const icons = {
  brand: 'M5 17v-3m7 3V7m7 10v-6',
  overview: 'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z',
  transactions: 'M4 7h16m-4-4 4 4-4 4M20 17H4m4-4-4 4 4 4',
  planning: 'M9 5H6a2 2 0 0 0-2 2v13a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1V7a2 2 0 0 0-2-2h-3M9 3h6v5H9zM8 12h8m-8 4h5',
  report: 'M4 20h16M7 16v-4m5 4V8m5 8V4',
  wallet: 'M20 8V6a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2m0 0a2 2 0 0 0 2 2h13a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2zm17 6h-5a2 2 0 0 0 0 4h5m-4.5-2h.01',
  repeat: 'm17 3 4 4-4 4M3 11V9a2 2 0 0 1 2-2h16M7 21l-4-4 4-4m14 0v2a2 2 0 0 1-2 2H3',
  target: 'M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0ZM18 12a6 6 0 1 1-12 0 6 6 0 0 1 12 0Zm-4 0a2 2 0 1 1-4 0 2 2 0 0 1 4 0Z',
  search: 'M11 18a7 7 0 1 0 0-14 7 7 0 0 0 0 14Zm5-2 4 4',
  plus: 'M12 5v14M5 12h14',
  logout: 'M10 17l5-5-5-5m5 5H3m9-8h7a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-7',
  arrow: 'M5 12h14m-6-6 6 6-6 6',
  income: 'M17 7 7 17m0-9v9h9',
  expense: 'M7 17 17 7m0 9V7H8',
  calendar: 'M7 3v4m10-4v4M4 10h16M6 5h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2Z',
  edit: 'm14 6 4 4M4 20l5-1L20 8a2.8 2.8 0 0 0-4-4L5 15l-1 5Z',
  close: 'm6 6 12 12M18 6 6 18',
  sparkles: 'M10 3l1.9 5.1L17 10l-5.1 1.9L10 17l-1.9-5.1L3 10l5.1-1.9L10 3ZM19 13l.8 2.2L22 16l-2.2.8L19 19l-.8-2.2L16 16l2.2-.8L19 13ZM19 3v4m-2-2h4',
  microphone: 'M12 3a3 3 0 0 1 3 3v6a3 3 0 1 1-6 0V6a3 3 0 0 1 3-3ZM5 11v1a7 7 0 0 0 14 0v-1m-7 8v3m-3 0h6',
  speaker: 'M4 9h4l5-4v14l-5-4H4V9Zm12 0a4 4 0 0 1 0 6m2-8a7 7 0 0 1 0 10',
  stop: 'M7 7h10v10H7z',
 upload: 'M12 16V4m-4 4 4-4 4 4M4 15v5h16v-5',
  send: 'M21 3 3 10l8 3 3 8 7-18ZM11 13l10-10',
} as const;

@Component({
  selector: 'app-icon',
  host: { 'aria-hidden': 'true' },
  template: `
    <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.7"
      stroke-linecap="round" stroke-linejoin="round" focusable="false">
      <path [attr.d]="paths[nome()]" />
    </svg>
  `,
  styles: `
    :host { display: inline-flex; width: 1em; height: 1em; flex: none; }
    svg { width: 100%; height: 100%; }
  `,
})
export class Icon {
  readonly nome = input.required<keyof typeof icons>();
  protected readonly paths = icons;
}
