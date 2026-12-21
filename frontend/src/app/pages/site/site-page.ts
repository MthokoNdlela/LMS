import { DatePipe, DecimalPipe, NgTemplateOutlet } from '@angular/common';
import { Component, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { CostExample, PublicPage } from '../../core/models';
import { Section, groupSections, iconFor, parseBlocks } from '../../core/site-content';
import { BannerArt, HeroArt, SiteIcon } from './site-art';

// One public page. The text comes from the approved page; on the cost page the calculator is worked out by the pricing service.
@Component({
  selector: 'app-site-page',
  imports: [DatePipe, DecimalPipe, NgTemplateOutlet, RouterLink, HeroArt, BannerArt, SiteIcon],
  styles: `
    :host { display: block; }
    .sr-only { position: absolute; width: 1px; height: 1px; overflow: hidden; clip: rect(0 0 0 0); white-space: nowrap; }
    h1 { color: var(--navy); margin: 0; font-size: clamp(1.9rem, 4.2vw, 2.9rem); line-height: 1.12; letter-spacing: -.02em; }
    h2 { color: var(--navy); margin: 0 0 .5rem; font-size: 1.2rem; letter-spacing: -.01em; }
    h3 { color: var(--navy); margin: 1.25rem 0 .25rem; font-size: 1.05rem; }
    p, li { line-height: 1.65; font-size: 1.05rem; max-width: 70ch; }
    p { margin: .5rem 0; }
    ul { margin: .4rem 0 0; padding-left: 1.2rem; }
    li::marker { color: var(--mint); }
    a { color: var(--blue); }

    .hero { display: grid; grid-template-columns: minmax(0, 1.1fr) minmax(0, .9fr); gap: 2rem; align-items: center; padding: 1.5rem 0 2rem; }
    .eyebrow { display: block; font-size: .85rem; font-weight: 700; letter-spacing: .06em; text-transform: uppercase; color: var(--mint); margin-bottom: .75rem; }
    .lead { font-size: 1.25rem; line-height: 1.55; color: var(--muted); max-width: 52ch; margin-top: 1rem; }
    .hero-actions { display: flex; flex-wrap: wrap; gap: .75rem; margin-top: 1.5rem; }
    .cta, .cta2 { display: inline-flex; align-items: center; justify-content: center; padding: .8rem 1.6rem; border-radius: 999px; text-decoration: none; font-weight: 600; min-height: 48px; box-sizing: border-box; transition: transform .15s, box-shadow .15s, background .15s; }
    .cta { background: linear-gradient(135deg, var(--blue), var(--navy)); color: #fff; box-shadow: 0 8px 20px rgba(18, 53, 91, .28); }
    .cta:hover { transform: translateY(-2px); box-shadow: 0 12px 26px rgba(18, 53, 91, .34); }
    .cta2 { color: var(--navy); border: 2px solid var(--navy); background: #fff; }
    .cta2:hover { background: var(--sky); }
    .trust { display: flex; flex-wrap: wrap; gap: .5rem 1.25rem; margin: 1.5rem 0 0; padding: 0; list-style: none; }
    .trust li { display: inline-flex; align-items: center; gap: .4rem; font-size: .95rem; color: var(--muted); }
    .trust svg { color: var(--mint); }

    .head { display: grid; grid-template-columns: minmax(0, 1fr) 260px; gap: 1.5rem; align-items: center; background: linear-gradient(135deg, var(--sky), #f3fbf9); border: 1px solid var(--line); border-radius: 24px; padding: 1.75rem 2rem; margin-bottom: 1.5rem; }
    .head .lead { font-size: 1.1rem; margin-top: .75rem; }

    .preview { display: inline-block; background: #fff4d6; color: #5c4400; padding: .35rem .8rem; border-radius: 999px; font-size: .9rem; margin: 0 0 .9rem; }

    .grid { display: grid; grid-template-columns: repeat(auto-fit, minmax(260px, 1fr)); gap: 1.1rem; margin-top: .5rem; }
    .card { background: #fff; border: 1px solid var(--line); border-radius: var(--radius); padding: 1.25rem 1.4rem; box-shadow: var(--shadow); }
    .card p:first-of-type { margin-top: 0; }
    .card .ico { display: inline-flex; align-items: center; justify-content: center; width: 48px; height: 48px; border-radius: 14px; background: var(--mint-soft); color: var(--mint); margin-bottom: .75rem; }
    .stack { display: grid; gap: 1.1rem; margin-top: .5rem; }

    .steps { list-style: none; margin: .5rem 0 0; padding: 0; display: grid; grid-template-columns: repeat(auto-fit, minmax(min(100%, 400px), 1fr)); gap: 1rem; }
    .step { display: grid; grid-template-columns: 52px minmax(0, 1fr); gap: 1rem; background: #fff; border: 1px solid var(--line); border-radius: var(--radius); padding: 1.1rem 1.3rem; box-shadow: var(--shadow); }
    .step .num { width: 44px; height: 44px; border-radius: 50%; display: inline-flex; align-items: center; justify-content: center; background: linear-gradient(135deg, var(--blue), var(--navy)); color: #fff; font-weight: 700; font-size: 1.1rem; }
    .step h2 { margin-top: .35rem; }
    .step p { margin-top: .25rem; }

    details { background: #fff; border: 1px solid var(--line); border-radius: 14px; box-shadow: var(--shadow); }
    details + details { margin-top: .75rem; }
    summary { cursor: pointer; padding: 1rem 1.25rem; font-weight: 600; color: var(--navy); font-size: 1.05rem; min-height: 44px; box-sizing: border-box; list-style: none; display: flex; align-items: center; justify-content: space-between; gap: 1rem; }
    summary::-webkit-details-marker { display: none; }
    summary::after { content: '+'; font-size: 1.5rem; line-height: 1; color: var(--mint); font-weight: 400; }
    details[open] summary::after { content: '\\2212'; }
    details[open] summary { border-bottom: 1px solid var(--line); }
    .answer { padding: .25rem 1.25rem 1rem; }

    .calc { margin-top: 1.5rem; background: linear-gradient(160deg, #fff, var(--sky)); border-color: #c9daee; }
    .calc h2 { font-size: 1.35rem; }
    .fields { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 1rem; margin-top: .75rem; }
    .calc label { display: block; font-weight: 600; margin-bottom: .3rem; }
    .calc input, .calc select { font: inherit; padding: .55rem .75rem; min-height: 48px; border: 1px solid #8a94a3; border-radius: 12px; width: 100%; box-sizing: border-box; background: #fff; }
    .calc input:focus-visible, .calc select:focus-visible { outline: 3px solid #1a73e8; outline-offset: 1px; }
    .total { display: flex; flex-wrap: wrap; gap: .5rem 2rem; align-items: baseline; margin-top: 1.25rem; padding: 1rem 1.25rem; border-radius: 14px; background: var(--navy); color: #fff; }
    .total .big { font-size: 1.9rem; font-weight: 700; letter-spacing: -.01em; }
    .total span { color: #dbe6f3; }
    .tables { display: grid; grid-template-columns: repeat(auto-fit, minmax(300px, 1fr)); gap: 0 2rem; }
    table { border-collapse: collapse; width: 100%; margin-top: .5rem; }
    th, td { text-align: left; padding: .5rem .5rem; border-bottom: 1px solid var(--line); font-size: 1rem; }
    th[scope='col'] { color: var(--muted); font-size: .9rem; font-weight: 600; }
    td.num, th.num { text-align: right; font-variant-numeric: tabular-nums; }
    .error { color: #8a1c1c; margin-top: .75rem; }
    .muted { color: var(--muted); font-size: .95rem; }

    @media (max-width: 820px) {
      .hero { grid-template-columns: 1fr; padding-top: .5rem; }
      .hero app-hero-art { max-width: 420px; margin: 0 auto; order: -1; }
      .head { grid-template-columns: 1fr; padding: 1.25rem; }
      .head app-banner-art { display: none; }
    }
    @media (max-width: 520px) {
      .step { grid-template-columns: 1fr; gap: .5rem; }
    }
  `,
  template: `
    @if (missing()) {
      <h1>Page not available</h1>
      <p>This page is not available right now. <a routerLink="/site">Go to the home page</a>.</p>
    } @else if (page(); as p) {
      @if (p.slug === 'home') {
        <section class="hero">
          <div>
            @if (p.isPreview) { <p class="preview" role="note">Preview: this page has not been approved yet.</p> }
            <span class="eyebrow" aria-hidden="true">Short term loans</span>
            <h1>{{ p.title }}</h1>
            @for (b of intro(); track $index) {
              @if (b.kind === 'paragraph') { <p class="lead">{{ b.text }}</p> }
              @if (b.kind === 'list') { <ul>@for (i of b.items; track $index) { <li>{{ i }}</li> }</ul> }
            }
            @if (!holding()) {
              <div class="hero-actions">
                <a class="cta" routerLink="/login">Sign in or create an account to apply</a>
                <a class="cta2" routerLink="/site/costs-and-fees">See what a loan costs</a>
              </div>
            }
          </div>
          <app-hero-art />
        </section>
      } @else {
        <section class="head">
          <div>
            @if (p.isPreview) { <p class="preview" role="note">Preview: this page has not been approved yet.</p> }
            <h1>{{ p.title }}</h1>
            @for (b of intro(); track $index) {
              @if (b.kind === 'paragraph') { <p class="lead">{{ b.text }}</p> }
              @if (b.kind === 'list') { <ul>@for (i of b.items; track $index) { <li>{{ i }}</li> }</ul> }
            }
          </div>
          <app-banner-art />
        </section>
      }

      @if (p.slug === 'how-it-works') {
        <ol class="steps">
          @for (s of sections(); track $index) {
            <li class="step">
              <span class="num" aria-hidden="true">{{ s.step ?? $index + 1 }}</span>
              <div>
                <h2><span class="sr-only">Step {{ s.step ?? $index + 1 }}: </span>{{ s.title }}</h2>
                <ng-container *ngTemplateOutlet="body; context: { $implicit: s }" />
              </div>
            </li>
          }
        </ol>
      } @else if (p.slug === 'faq') {
        <div>
          @for (s of sections(); track $index) {
            <details>
              <summary>{{ s.title }}</summary>
              <div class="answer"><ng-container *ngTemplateOutlet="body; context: { $implicit: s }" /></div>
            </details>
          }
        </div>
      } @else if (p.slug === 'home') {
        <div class="grid">
          @for (s of sections(); track $index) {
            <section class="card">
              <span class="ico"><app-site-icon [name]="icon(s.title)" /></span>
              <h2>{{ s.title }}</h2>
              <ng-container *ngTemplateOutlet="body; context: { $implicit: s }" />
            </section>
          }
        </div>
      } @else {
        <div class="stack">
          @for (s of sections(); track $index) {
            <section class="card">
              <h2>{{ s.title }}</h2>
              <ng-container *ngTemplateOutlet="body; context: { $implicit: s }" />
            </section>
          }
        </div>
      }

      @if (p.slug === 'costs-and-fees' && !holding()) {
        <section class="card calc" aria-labelledby="calc-title">
          <h2 id="calc-title">See what a loan would cost</h2>
          <div class="fields">
            <div>
              <label for="amount">How much do you want to borrow (rand)?</label>
              <input id="amount" type="number" inputmode="numeric" min="1" [value]="amount()" (input)="setAmount($any($event.target).value)" />
            </div>
            <div>
              <label for="term">For how many months?</label>
              <select id="term" (change)="setTerm($any($event.target).value)">
                @for (m of months(); track m) { <option [value]="m" [selected]="m === term()">{{ m }} {{ m === 1 ? 'month' : 'months' }}</option> }
              </select>
            </div>
          </div>
          <div aria-live="polite">
            @if (calcError()) { <p class="error" role="alert">{{ calcError() }}</p> }
            @if (cost(); as c) {
              <div class="total">
                <span>Total you pay back</span>
                <span class="big">R{{ c.totalRepayable | number: '1.2-2' }}</span>
              </div>
              <div class="tables">
                <div>
                  <h3>Your example</h3>
                  <table>
                    <tbody>
                      <tr><th scope="row">Amount you borrow</th><td class="num">R{{ c.amount | number: '1.2-2' }}</td></tr>
                      <tr><th scope="row">Interest rate</th><td class="num">{{ c.monthlyRatePercent | number: '1.0-2' }}% a month</td></tr>
                      <tr><th scope="row">Initiation fee (once)</th><td class="num">R{{ c.initiationFee | number: '1.2-2' }}</td></tr>
                      <tr><th scope="row">Service fee</th><td class="num">R{{ c.serviceFeePerMonth | number: '1.2-2' }} a month</td></tr>
                      <tr><th scope="row">Total interest</th><td class="num">R{{ c.totalInterest | number: '1.2-2' }}</td></tr>
                      <tr><th scope="row">Total cost of credit</th><td class="num">R{{ c.totalCostOfCredit | number: '1.2-2' }}</td></tr>
                      <tr><th scope="row"><strong>Total you pay back</strong></th><td class="num"><strong>R{{ c.totalRepayable | number: '1.2-2' }}</strong></td></tr>
                    </tbody>
                  </table>
                </div>
                <div>
                  <h3>Your instalments</h3>
                  <table>
                    <thead><tr><th scope="col">Instalment</th><th scope="col">Due</th><th scope="col" class="num">Amount</th></tr></thead>
                    <tbody>@for (i of c.instalments; track i.number) { <tr><td>{{ i.number }}</td><td>{{ i.dueDate | date: 'd MMM yyyy' }}</td><td class="num">R{{ i.amount | number: '1.2-2' }}</td></tr> }</tbody>
                  </table>
                </div>
              </div>
              <p class="muted">{{ c.note }} Worked out on {{ c.calculatedOn | date: 'd MMM yyyy' }} with our live prices.@if (c.isTest) { <strong> Test mode.</strong> }</p>
            }
          </div>
        </section>
      }
    } @else {
      <p>Loading…</p>
    }

    <ng-template #body let-s>
      @for (b of s.blocks; track $index) {
        @if (b.kind === 'paragraph') { <p>{{ b.text }}</p> }
        @if (b.kind === 'list') { <ul>@for (i of b.items; track $index) { <li>{{ i }}</li> }</ul> }
      }
    </ng-template>
  `,
})
export class SitePageView {
  private readonly api = inject(Api);

  // Bound from the route (:slug), or fixed to 'home' for the front page.
  readonly slug = input<string>('home');

  protected readonly page = signal<PublicPage | null>(null);
  protected readonly intro = signal<ReturnType<typeof groupSections>['intro']>([]);
  protected readonly sections = signal<Section[]>([]);
  protected readonly icon = iconFor;
  protected readonly missing = signal(false);
  protected readonly holding = signal(false);

  protected readonly amount = signal(2000);
  protected readonly term = signal(3);
  protected readonly months = signal([1, 2, 3, 4, 5, 6]);
  protected readonly cost = signal<CostExample | null>(null);
  protected readonly calcError = signal<string | null>(null);
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor() {
    effect(() => this.load(this.slug()));
  }

  private load(slug: string): void {
    this.page.set(null);
    this.missing.set(false);
    this.api.getJson<PublicPage>(`public/pages/${slug}`).subscribe({
      next: (p) => {
        this.page.set(p);
        const g = groupSections(parseBlocks(p.body));
        this.intro.set(g.intro);
        this.sections.set(g.sections);
        if (p.slug === 'costs-and-fees') this.calculate();
      },
      error: () => this.missing.set(true),
    });
    this.api.getJson<{ holding: boolean; maxAmount: number; maxTermMonths: number }>('public/site').subscribe({
      next: (s) => {
        this.holding.set(s.holding);
        this.months.set(Array.from({ length: Math.max(1, s.maxTermMonths) }, (_, i) => i + 1));
      },
    });
  }

  protected setAmount(value: string): void {
    this.amount.set(Number(value));
    this.later();
  }

  protected setTerm(value: string): void {
    this.term.set(Number(value));
    this.later();
  }

  // Wait for the visitor to stop typing before asking the pricing service.
  private later(): void {
    clearTimeout(this.timer);
    this.timer = setTimeout(() => this.calculate(), 350);
  }

  private calculate(): void {
    this.api.getJson<CostExample>('public/cost-example', { amount: this.amount(), termMonths: this.term() }).subscribe({
      next: (c) => { this.cost.set(c); this.calcError.set(null); },
      error: (e: unknown) => { this.cost.set(null); this.calcError.set(apiError(e)); },
    });
  }
}
