import { Component, input } from '@angular/core';

// Pictures for the public website. They are drawn here as SVG, so there are no image files to download, nothing is fetched from
// another site, and they stay sharp at any size. They are decoration only, so screen readers skip them (aria-hidden).

// The small mark beside the company name.
@Component({
  selector: 'app-logo-mark',
  styles: `:host { display: inline-flex; } svg { display: block; }`,
  template: `
    <svg width="34" height="34" viewBox="0 0 34 34" aria-hidden="true" focusable="false">
      <defs>
        <linearGradient id="lm-g" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stop-color="#2f7fd6" />
          <stop offset="1" stop-color="#12355b" />
        </linearGradient>
      </defs>
      <rect width="34" height="34" rx="9" fill="url(#lm-g)" />
      <path d="M21.5 11.2a7.2 7.2 0 1 0 0 11.6" fill="none" stroke="#fff" stroke-width="3" stroke-linecap="round" />
      <circle cx="23.6" cy="17" r="2.1" fill="#7be0cf" />
    </svg>
  `,
})
export class LogoMark {}

// The big picture at the top of the front page: a phone showing an approved loan, with coins, a shield and a calendar around it.
@Component({
  selector: 'app-hero-art',
  styles: `:host { display: block; } svg { display: block; width: 100%; height: auto; }
    @media (prefers-reduced-motion: no-preference) {
      .float { animation: float 6s ease-in-out infinite; }
      .float.b { animation-delay: -2s; }
      .float.c { animation-delay: -4s; }
      @keyframes float { 0%, 100% { transform: translateY(0); } 50% { transform: translateY(-8px); } }
    }`,
  template: `
    <svg viewBox="0 0 520 440" aria-hidden="true" focusable="false">
      <defs>
        <linearGradient id="ha-blob" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stop-color="#cfe3fb" />
          <stop offset="1" stop-color="#e3f6f1" />
        </linearGradient>
        <linearGradient id="ha-phone" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0" stop-color="#1b4f86" />
          <stop offset="1" stop-color="#0d2a4a" />
        </linearGradient>
        <linearGradient id="ha-coin" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stop-color="#ffd76a" />
          <stop offset="1" stop-color="#f0a92b" />
        </linearGradient>
        <linearGradient id="ha-ok" x1="0" y1="0" x2="1" y2="1">
          <stop offset="0" stop-color="#37c9ac" />
          <stop offset="1" stop-color="#14967f" />
        </linearGradient>
        <filter id="ha-shadow" x="-20%" y="-20%" width="140%" height="150%">
          <feDropShadow dx="0" dy="10" stdDeviation="12" flood-color="#12355b" flood-opacity=".22" />
        </filter>
      </defs>

      <path d="M98 70c52-46 150-62 224-30 70 30 128 20 156 86 28 66-4 122-30 176-30 62-110 88-190 78-80-10-150 8-190-52C26 270 4 214 20 160 32 118 62 100 98 70z" fill="url(#ha-blob)" />
      <circle cx="446" cy="74" r="10" fill="#7be0cf" opacity=".7" />
      <circle cx="60" cy="330" r="7" fill="#2f7fd6" opacity=".35" />
      <circle cx="470" cy="360" r="14" fill="#ffd76a" opacity=".55" />

      <!-- phone -->
      <g filter="url(#ha-shadow)">
        <rect x="170" y="38" width="190" height="350" rx="30" fill="url(#ha-phone)" />
        <rect x="180" y="50" width="170" height="326" rx="22" fill="#f7fafe" />
        <rect x="236" y="56" width="58" height="9" rx="4.5" fill="#0d2a4a" />
      </g>
      <!-- screen -->
      <rect x="196" y="86" width="138" height="14" rx="7" fill="#dbe6f3" />
      <circle cx="265" cy="150" r="31" fill="url(#ha-ok)" />
      <path d="M250 150l11 11 20-22" fill="none" stroke="#fff" stroke-width="7" stroke-linecap="round" stroke-linejoin="round" />
      <rect x="219" y="196" width="92" height="12" rx="6" fill="#12355b" />
      <rect x="233" y="216" width="64" height="9" rx="4.5" fill="#b8c7da" />
      <rect x="196" y="244" width="138" height="42" rx="12" fill="#ffffff" stroke="#dbe6f3" />
      <rect x="208" y="257" width="52" height="8" rx="4" fill="#12355b" />
      <rect x="208" y="271" width="34" height="7" rx="3.5" fill="#b8c7da" />
      <rect x="300" y="258" width="22" height="18" rx="9" fill="#37c9ac" />
      <rect x="196" y="296" width="138" height="42" rx="12" fill="#ffffff" stroke="#dbe6f3" />
      <rect x="208" y="309" width="44" height="8" rx="4" fill="#12355b" />
      <rect x="208" y="323" width="62" height="7" rx="3.5" fill="#b8c7da" />
      <rect x="300" y="310" width="22" height="18" rx="9" fill="#dbe6f3" />
      <rect x="214" y="348" width="102" height="20" rx="10" fill="#12355b" />

      <!-- floating card: affordability shield -->
      <g class="float" filter="url(#ha-shadow)">
        <rect x="44" y="112" width="150" height="70" rx="16" fill="#fff" />
        <path d="M82 128l22 8v14c0 13-9 21-22 26-13-5-22-13-22-26v-14z" fill="#e3f6f1" stroke="#14967f" stroke-width="2.5" stroke-linejoin="round" />
        <path d="M73 148l7 7 12-14" fill="none" stroke="#14967f" stroke-width="3.5" stroke-linecap="round" stroke-linejoin="round" />
        <rect x="114" y="130" width="64" height="9" rx="4.5" fill="#12355b" />
        <rect x="114" y="146" width="46" height="8" rx="4" fill="#b8c7da" />
        <rect x="114" y="160" width="54" height="8" rx="4" fill="#b8c7da" />
      </g>

      <!-- floating card: calendar -->
      <g class="float b" filter="url(#ha-shadow)">
        <rect x="338" y="226" width="136" height="110" rx="16" fill="#fff" />
        <path d="M338 242a16 16 0 0 1 16-16h104a16 16 0 0 1 16 16v14H338z" fill="#12355b" />
        <rect x="362" y="218" width="7" height="18" rx="3.5" fill="#7be0cf" />
        <rect x="443" y="218" width="7" height="18" rx="3.5" fill="#7be0cf" />
        <g fill="#dbe6f3">
          <rect x="356" y="270" width="16" height="13" rx="4" /><rect x="380" y="270" width="16" height="13" rx="4" />
          <rect x="404" y="270" width="16" height="13" rx="4" /><rect x="428" y="270" width="16" height="13" rx="4" />
          <rect x="356" y="294" width="16" height="13" rx="4" /><rect x="380" y="294" width="16" height="13" rx="4" />
          <rect x="428" y="294" width="16" height="13" rx="4" />
        </g>
        <rect x="404" y="294" width="16" height="13" rx="4" fill="#37c9ac" />
        <rect x="356" y="318" width="16" height="9" rx="4" fill="#dbe6f3" /><rect x="380" y="318" width="16" height="9" rx="4" fill="#dbe6f3" />
      </g>

      <!-- coins -->
      <g class="float c">
        <circle cx="132" cy="296" r="30" fill="url(#ha-coin)" />
        <circle cx="132" cy="296" r="22" fill="none" stroke="#fff" stroke-opacity=".7" stroke-width="2.5" />
        <text x="132" y="305" text-anchor="middle" font-size="25" font-weight="700" fill="#8a5a00" font-family="Segoe UI, system-ui, sans-serif">R</text>
        <circle cx="86" cy="338" r="20" fill="url(#ha-coin)" />
        <circle cx="86" cy="338" r="14" fill="none" stroke="#fff" stroke-opacity=".7" stroke-width="2" />
        <text x="86" y="345" text-anchor="middle" font-size="17" font-weight="700" fill="#8a5a00" font-family="Segoe UI, system-ui, sans-serif">R</text>
      </g>
    </svg>
  `,
})
export class HeroArt {}

// Line icons for the section cards. One drawing per name; anything unknown gets the document icon.
@Component({
  selector: 'app-site-icon',
  styles: `:host { display: inline-flex; } svg { display: block; }`,
  template: `
    <svg width="26" height="26" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false">
      @switch (name()) {
        @case ('shield') { <path d="M12 3l7 2.6v5.6c0 4.6-3 7.8-7 9.8-4-2-7-5.2-7-9.8V5.6z" /><path d="M8.8 12.2l2.2 2.2 4.2-4.6" /> }
        @case ('coins') { <ellipse cx="12" cy="6" rx="7" ry="3" /><path d="M5 6v6c0 1.7 3.1 3 7 3s7-1.3 7-3V6" /><path d="M5 12v6c0 1.7 3.1 3 7 3s7-1.3 7-3v-6" /> }
        @case ('choices') { <path d="M4 7h10M18 7h2M4 17h2M10 17h10" /><circle cx="16" cy="7" r="2" /><circle cx="8" cy="17" r="2" /> }
        @case ('user') { <circle cx="12" cy="8" r="3.6" /><path d="M4.5 20c.8-3.8 3.8-5.8 7.5-5.8s6.7 2 7.5 5.8" /> }
        @case ('building') { <path d="M4 21V6l8-3 8 3v15" /><path d="M2.5 21h19" /><path d="M9 9h1.5M13.5 9H15M9 13h1.5M13.5 13H15" /><path d="M10.5 21v-4h3v4" /> }
        @case ('chat') { <path d="M4 5h16v11H10l-5 4v-4H4z" /><path d="M8 9.5h8M8 12.5h5" /> }
        @case ('scale') { <path d="M12 4v16M8 20h8" /><path d="M5 7h14" /><path d="M5 7l-3 7a3.2 3.2 0 0 0 6 0zM19 7l-3 7a3.2 3.2 0 0 0 6 0z" /> }
        @case ('question') { <circle cx="12" cy="12" r="9" /><path d="M9.6 9.4a2.5 2.5 0 1 1 3.6 2.2c-.8.4-1.2.9-1.2 1.8" /><path d="M12 16.6v.1" /> }
        @case ('calendar') { <rect x="4" y="5" width="16" height="15" rx="3" /><path d="M4 10h16M8 3v4M16 3v4" /> }
        @default { <path d="M7 3h7l4 4v14H7z" /><path d="M14 3v4h4M9.5 12h5M9.5 16h5" /> }
      }
    </svg>
  `,
})
export class SiteIcon {
  readonly name = input<string>('document');
}

// A narrower picture for the top of the inner pages.
@Component({
  selector: 'app-banner-art',
  styles: `:host { display: block; } svg { display: block; width: 100%; height: auto; }`,
  template: `
    <svg viewBox="0 0 300 150" aria-hidden="true" focusable="false">
      <circle cx="226" cy="74" r="62" fill="#cfe3fb" />
      <circle cx="262" cy="30" r="10" fill="#7be0cf" opacity=".8" />
      <circle cx="170" cy="126" r="7" fill="#ffd76a" />
      <rect x="120" y="26" width="104" height="100" rx="14" fill="#fff" stroke="#c4d6ea" stroke-width="2" />
      <rect x="134" y="42" width="48" height="9" rx="4.5" fill="#12355b" />
      <rect x="134" y="60" width="76" height="7" rx="3.5" fill="#b8c7da" />
      <rect x="134" y="74" width="68" height="7" rx="3.5" fill="#b8c7da" />
      <rect x="134" y="88" width="72" height="7" rx="3.5" fill="#b8c7da" />
      <circle cx="206" cy="108" r="22" fill="#37c9ac" />
      <path d="M196 108l7 7 12-14" fill="none" stroke="#fff" stroke-width="5" stroke-linecap="round" stroke-linejoin="round" />
    </svg>
  `,
})
export class BannerArt {}
