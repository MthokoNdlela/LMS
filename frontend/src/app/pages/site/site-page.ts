import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, effect, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { CostExample, PublicPage } from '../../core/models';
import { Block, parseBlocks } from '../../core/site-content';

// One public page. The text comes from the approved page; on the cost page the calculator is worked out by the pricing service.
@Component({
  selector: 'app-site-page',
  imports: [DatePipe, DecimalPipe, RouterLink],
  styles: `
    :host { display: block; }
    h1 { color: #12355b; margin-top: 0; }
    h2 { color: #12355b; margin-top: 1.6rem; font-size: 1.25rem; }
    p, li { line-height: 1.6; font-size: 1.05rem; max-width: 70ch; }
    .card { background: #fff; border: 1px solid #d9dee5; border-radius: 8px; padding: 1rem 1.25rem; margin-top: 1.5rem; }
    .preview { background: #fff4d6; padding: .5rem .75rem; border-radius: 6px; }
    .cta { display: inline-block; margin-top: 1rem; padding: .75rem 1.4rem; background: #12355b; color: #fff; border-radius: 6px; text-decoration: none; min-height: 44px; }
    .calc label { display: block; font-weight: 600; margin-top: .75rem; }
    .calc input, .calc select { font: inherit; padding: .55rem; min-height: 44px; border: 1px solid #8a94a3; border-radius: 6px; width: 100%; max-width: 320px; box-sizing: border-box; }
    table { border-collapse: collapse; width: 100%; max-width: 560px; margin-top: .5rem; }
    th, td { text-align: left; padding: .4rem .5rem; border-bottom: 1px solid #e3e7ec; }
    td.num, th.num { text-align: right; }
    .error { color: #8a1c1c; margin-top: .75rem; }
    .muted { color: #4a5565; font-size: .95rem; }
  `,
  template: `
    @if (missing()) {
      <h1>Page not available</h1>
      <p>This page is not available right now. <a routerLink="/site">Go to the home page</a>.</p>
    } @else if (page(); as p) {
      <h1>{{ p.title }}</h1>
      @if (p.isPreview) { <p class="preview" role="note">Preview: this page has not been approved yet.</p> }
      @for (b of blocks(); track $index) {
        @switch (b.kind) {
          @case ('heading') { <h2>{{ b.text }}</h2> }
          @case ('paragraph') { <p>{{ b.text }}</p> }
          @case ('list') { <ul>@for (i of b.items; track $index) { <li>{{ i }}</li> }</ul> }
        }
      }
      @if (p.slug === 'home' && !holding()) { <a class="cta" routerLink="/login">Sign in or create an account to apply</a> }
      @if (p.slug === 'costs-and-fees' && !holding()) {
        <section class="card calc" aria-labelledby="calc-title">
          <h2 id="calc-title" style="margin-top:0">See what a loan would cost</h2>
          <label for="amount">How much do you want to borrow (rand)?</label>
          <input id="amount" type="number" inputmode="numeric" min="1" [value]="amount()" (input)="setAmount($any($event.target).value)" />
          <label for="term">For how many months?</label>
          <select id="term" (change)="setTerm($any($event.target).value)">
            @for (m of months(); track m) { <option [value]="m" [selected]="m === term()">{{ m }} {{ m === 1 ? 'month' : 'months' }}</option> }
          </select>
          <div aria-live="polite">
            @if (calcError()) { <p class="error" role="alert">{{ calcError() }}</p> }
            @if (cost(); as c) {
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
              <h3>Your instalments</h3>
              <table>
                <thead><tr><th scope="col">Instalment</th><th scope="col">Due</th><th scope="col" class="num">Amount</th></tr></thead>
                <tbody>@for (i of c.instalments; track i.number) { <tr><td>{{ i.number }}</td><td>{{ i.dueDate | date: 'd MMM yyyy' }}</td><td class="num">R{{ i.amount | number: '1.2-2' }}</td></tr> }</tbody>
              </table>
              <p class="muted">{{ c.note }} Worked out on {{ c.calculatedOn | date: 'd MMM yyyy' }} with our live prices.@if (c.isTest) { <strong> Test mode.</strong> }</p>
            }
          </div>
        </section>
      }
    } @else {
      <p>Loading…</p>
    }
  `,
})
export class SitePageView {
  private readonly api = inject(Api);

  // Bound from the route (:slug), or fixed to 'home' for the front page.
  readonly slug = input<string>('home');

  protected readonly page = signal<PublicPage | null>(null);
  protected readonly blocks = signal<Block[]>([]);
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
        this.blocks.set(parseBlocks(p.body));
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
