import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { apiError, apiErrorFromBlob } from '../../core/errors';
import { humanize } from '../../core/format';
import {
  InsuranceOutcome, InsuranceScreen, MarketingScreen, QuotationScreen, StatusView, UnderstandingView, countdown,
} from '../../core/journey';
import { IdleGuard } from './idle-guard';

type View = 'quotation' | 'insurance' | 'accept' | 'understanding' | 'marketing';

const VIEWS: { key: View; label: string }[] = [
  { key: 'quotation', label: 'Your quotation' },
  { key: 'insurance', label: 'Insurance' },
  { key: 'accept', label: 'Accept' },
  { key: 'understanding', label: 'Check you understand' },
  { key: 'marketing', label: 'Marketing choices' },
];

// 10.5 and 10.6: the quotation (Form 20) and the three screens that come before the agreement. The API makes every
// step mandatory, so none can be skipped by going straight to a later page.
@Component({
  selector: 'app-offer-flow',
  imports: [FormsModule, RouterLink, DecimalPipe, DatePipe, IdleGuard],
  template: `
    <app-idle-guard />
    <div class="page">
      <div class="page-header"><h1>Your loan offer</h1>@if (status(); as s) { <span class="sub">{{ s.applicationNumber }}</span> }</div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (notice()) { <div class="alert success" role="status">{{ notice() }}</div> }

      @if (status(); as s) {
        @if (s.state !== 'Approved' && s.state !== 'Expired') {
          <div class="card"><p>{{ s.message }}</p><a class="btn" [routerLink]="['/applications', s.id]">Back to my application</a></div>
        } @else {
          <ol class="steps" aria-label="Progress">
            @for (v of views; track v.key; let i = $index) {
              <li [class.current]="view() === v.key" [class.done]="done(v.key)" [attr.aria-current]="view() === v.key ? 'step' : null">
                <span class="n">{{ i + 1 }}</span> {{ v.label }}
              </li>
            }
          </ol>

          @switch (view()) {
            @case ('quotation') {
              @if (quotation(); as q) {
                <section class="card" aria-labelledby="q-title">
                  <h2 id="q-title">Quotation {{ q.quotationNumber }}</h2>
                  @if (q.expired) {
                    <div class="alert error" role="alert">This quotation has expired. Ask for a new one. We will check your details again, and the price may change.</div>
                    <div class="actions"><button class="btn primary" type="button" [disabled]="busy()" (click)="newQuotation()">Ask for a new quotation</button></div>
                  } @else {
                    <p class="countdown" aria-live="off"><strong>Valid until {{ q.expiresOn }}.</strong> Time left: <span>{{ left() }}</span>. The price below will not change until then.</p>
                  }
                  @if (q.isTest) { <div class="alert info">TEST: this is not a real quotation.</div> }

                  <h3>In short</h3>
                  <table class="table">
                    <tbody>
                      <tr><td>Amount you receive</td><td class="num">R{{ q.principal | number: '1.2-2' }}</td></tr>
                      <tr><td>Number of monthly payments</td><td class="num">{{ q.termMonths }}</td></tr>
                      <tr><td>Interest rate</td><td class="num">{{ q.monthlyRatePercent }}% a month</td></tr>
                      <tr><td>Initiation fee (once)</td><td class="num">R{{ q.initiationFee | number: '1.2-2' }}</td></tr>
                      <tr><td>Service fee</td><td class="num">R{{ q.serviceFeePerMonth | number: '1.2-2' }} a month</td></tr>
                      @if (q.insurancePremiumPerMonth > 0) { <tr><td>Credit life insurance</td><td class="num">R{{ q.insurancePremiumPerMonth | number: '1.2-2' }} a month</td></tr> }
                      <tr><td><strong>Total cost of the loan</strong></td><td class="num"><strong>R{{ q.totalCostOfCredit | number: '1.2-2' }}</strong></td></tr>
                      <tr><td><strong>You pay back in total</strong></td><td class="num"><strong>R{{ q.totalRepayable | number: '1.2-2' }}</strong></td></tr>
                    </tbody>
                  </table>
                  <table class="table mt">
                    <thead><tr><th>Payment</th><th>Date</th><th class="num">Amount</th></tr></thead>
                    <tbody>@for (l of q.schedule; track l.number) { <tr><td>{{ l.number }}</td><td>{{ l.dueDate }}</td><td class="num">R{{ l.total | number: '1.2-2' }}</td></tr> }</tbody>
                  </table>

                  <h3>The full quotation (Form 20)</h3>
                  <p class="muted">Please read all of it. Scroll to the end.</p>
                  <pre class="document scroll" tabindex="0" role="region" aria-label="Full quotation" (scroll)="onScroll($event)" #doc>{{ q.documentText }}</pre>
                  <p class="muted">
                    @if (q.deliveredAt) { We also sent it to you by {{ humanize(q.deliveredVia) }} on {{ q.deliveredAt | date: 'medium' }}. }
                    This copy is free.
                    <button class="link" type="button" (click)="download()">Download a copy you can print or save as PDF</button>
                  </p>
                  @if (!q.expired) {
                    <div class="actions">
                      <button class="btn primary" type="button" [disabled]="busy() || (!readAll() && !q.viewedInFullAt)" (click)="finishedReading()">
                        I have read the whole quotation
                      </button>
                      @if (!readAll() && !q.viewedInFullAt) { <span class="muted">Scroll to the end of the quotation first.</span> }
                    </div>
                  }
                </section>
              } @else {
                <section class="card">
                  <h2>Your quotation</h2>
                  <p>We have checked your application and can now make you a quotation. It shows exactly what the loan will cost.</p>
                  <div class="actions"><button class="btn primary" type="button" [disabled]="busy()" (click)="newQuotation()">Show me my quotation</button></div>
                </section>
              }
            }

            @case ('insurance') {
              @if (insurance(); as ins) {
                <section class="card" aria-labelledby="i-title">
                  <h2 id="i-title">Insurance on this loan</h2>
                  <p>You do not have to buy insurance from us. Nothing is chosen for you. Please pick one option.</p>
                  <fieldset class="question">
                    <legend>What do you want to do?</legend>
                    <label class="option"><input type="radio" name="ins" value="Declined" [(ngModel)]="insChoice" /> {{ ins.noCoverText }}</label>
                    @if (ins.lenderPolicyOffered) {
                      <label class="option"><input type="radio" name="ins" value="LenderPolicy" [(ngModel)]="insChoice" /> I want the lender's credit life policy</label>
                    }
                    <label class="option"><input type="radio" name="ins" value="OwnPolicy" [(ngModel)]="insChoice" /> {{ ins.ownPolicyText }}</label>
                  </fieldset>

                  @if (insChoice() === 'LenderPolicy') {
                    @for (o of ins.lenderOptions; track o.cover) {
                      <div class="question">
                        <label class="option"><input type="radio" name="cover" [value]="o.cover" [(ngModel)]="insCover" /> {{ o.name }}: R{{ o.premiumPerMonth | number: '1.2-2' }} a month</label>
                        <pre class="document">{{ o.form21Text }}</pre>
                      </div>
                    }
                    <p class="muted">Choosing our policy changes the cost of your loan, so we make you a new quotation to read and accept.</p>
                  } @else if (ins.lenderOptions.length > 0) {
                    <details class="help"><summary>What would our policy cost? (Form 21)</summary><pre class="document">{{ ins.lenderOptions[0].form21Text }}</pre></details>
                  }

                  @if (insChoice() === 'OwnPolicy') {
                    <div class="form-grid">
                      <div class="field"><label for="insurer">Name of your insurer</label><input id="insurer" [(ngModel)]="ownInsurer" name="ownInsurer" /></div>
                      <div class="field"><label for="pol">Policy number</label><input id="pol" [(ngModel)]="ownPolicy" name="ownPolicy" /></div>
                      <div class="field"><label for="cov">Amount the policy pays out (rand)</label><input id="cov" type="number" [(ngModel)]="ownCover" name="ownCover" /></div>
                      <div class="field"><label for="prem">What you pay for it each month (rand)</label><input id="prem" type="number" [(ngModel)]="ownPremium" name="ownPremium" /></div>
                      <div class="field wide"><label class="check"><input type="checkbox" [(ngModel)]="ownConfirmed" name="ownConfirmed" /> My policy pays out what I owe on this loan if I die</label></div>
                    </div>
                  }
                  @if (ins.current) { <p class="muted">Your last choice: {{ humanize(ins.current.choice) }}.</p> }
                  <div class="actions"><button class="btn primary" type="button" [disabled]="busy() || !insChoice()" (click)="saveInsurance()">Save my choice</button></div>
                </section>
              }
            }

            @case ('accept') {
              @if (quotation(); as q) {
                <section class="card" aria-labelledby="a-title">
                  <h2 id="a-title">Accept the quotation</h2>
                  <p>Quotation {{ q.quotationNumber }}: R{{ q.principal | number: '1.2-2' }} over {{ q.termMonths }} months, R{{ q.totalRepayable | number: '1.2-2' }} to pay back in total.</p>
                  <p class="muted">Accepting means you are happy with this price. It does <strong>not</strong> sign anything and you do not owe anything yet. Next we check that you understand the loan, then you read and sign the agreement.</p>
                  <div class="actions">
                    <button class="btn primary" type="button" [disabled]="busy() || q.expired" (click)="accept()">Accept this quotation</button>
                    <button class="btn" type="button" (click)="view.set('quotation')">Read it again</button>
                  </div>
                </section>
              }
            }

            @case ('understanding') {
              <section class="card" aria-labelledby="u-title">
                <h2 id="u-title">Check that you understand the loan</h2>
                @if (check(); as c) {
                  @if (c.completed) {
                    @if (c.passed) { <p>Well done. You can go on.</p> } @else {
                      <p role="status">Some answers were not right. That is fine: a member of our staff will explain the loan to you and then you can go on.</p>
                    }
                  } @else {
                    <p class="muted">These questions are about your own loan. Choose the answer you think is right.</p>
                    @for (q of c.questions; track q.id; let qi = $index) {
                      <fieldset class="question">
                        <legend>{{ q.text }}</legend>
                        @for (o of q.options; track $index; let oi = $index) {
                          <label class="option"><input type="radio" [name]="'q' + q.id" [value]="oi" [ngModel]="answers()[qi]" (ngModelChange)="setAnswer(qi, $event)" /> {{ o }}</label>
                        }
                      </fieldset>
                    }
                    <div class="actions"><button class="btn primary" type="button" [disabled]="busy() || answers().length < c.questions.length || answers().includes(-1)" (click)="sendAnswers()">Send my answers</button></div>
                  }
                } @else { <p>Loading…</p> }
              </section>
            }

            @case ('marketing') {
              @if (marketing(); as m) {
                <section class="card" aria-labelledby="m-title">
                  <h2 id="m-title">How may we contact you about other offers?</h2>
                  <p>{{ m.intro }}</p>
                  @for (o of m.options; track o.key) {
                    <label class="option"><input type="checkbox" [checked]="mk()[o.key]" (change)="setMk(o.key, $any($event.target).checked)" /> {{ o.text }}</label>
                  }
                  <p class="muted">Wording version {{ m.wordingVersion }}. Your choices are written down with the time you made them.</p>
                  <div class="actions"><button class="btn primary" type="button" [disabled]="busy()" (click)="saveMarketing()">Save my choices and go on</button></div>
                </section>
              }
            }
          }
        }
      } @else if (!error()) { <p>Loading…</p> }
    </div>
  `,
  styles: `
    .steps { list-style: none; display: flex; flex-wrap: wrap; gap: 6px 14px; padding: 0; margin: 0 0 16px; }
    .steps li { color: var(--muted); display: flex; gap: 6px; align-items: center; }
    .steps li.current { color: var(--primary); font-weight: 700; } .steps li.done { color: var(--good); }
    .steps .n { display: inline-grid; place-items: center; width: 26px; height: 26px; border-radius: 50%; border: 2px solid currentColor; font-size: 13px; }
    .scroll { max-height: 320px; overflow: auto; }
    .link { background: none; border: none; color: var(--primary); cursor: pointer; font: inherit; text-decoration: underline; min-height: 32px; }
    .btn { min-height: 44px; } input[type='radio'], input[type='checkbox'] { width: 22px; height: 22px; } .option { min-height: 44px; align-items: center; }
    .help { margin: 12px 0; }
  `,
})
export class OfferFlow implements OnInit, OnDestroy {
  private readonly api = inject(Api);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected readonly views = VIEWS;
  protected readonly humanize = humanize;
  protected readonly status = signal<StatusView | null>(null);
  protected readonly quotation = signal<QuotationScreen | null>(null);
  protected readonly insurance = signal<InsuranceScreen | null>(null);
  protected readonly check = signal<UnderstandingView | null>(null);
  protected readonly marketing = signal<MarketingScreen | null>(null);
  protected readonly view = signal<View>('quotation');
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly readAll = signal(false);
  protected readonly now = signal(Date.now());
  protected readonly left = computed(() => {
    const q = this.quotation();
    return q ? countdown(q.expiresAtUtc, this.now()).text : '';
  });

  protected readonly insChoice = signal<'Declined' | 'LenderPolicy' | 'OwnPolicy' | ''>('');
  protected readonly insCover = signal<'Life' | 'LifeAndDisability'>('Life');
  protected readonly ownInsurer = signal('');
  protected readonly ownPolicy = signal('');
  protected readonly ownCover = signal<number | null>(null);
  protected readonly ownPremium = signal<number | null>(null);
  protected readonly ownConfirmed = signal(false);
  protected readonly answers = signal<number[]>([]);
  // Every box starts empty.
  protected readonly mk = signal<Record<string, boolean>>({ telemarketing: false, listSharing: false, massMessages: false, limitIncreases: false });

  private id = 0;
  private tick: ReturnType<typeof setInterval> | null = null;
  private opened = false;

  ngOnInit(): void {
    this.id = Number(this.route.snapshot.paramMap.get('id'));
    this.tick = setInterval(() => this.now.set(Date.now()), 1000);
    this.refresh();
  }

  ngOnDestroy(): void {
    if (this.tick) clearInterval(this.tick);
  }

  protected done(key: View): boolean {
    const p = this.status()?.progress;
    if (!p) return false;
    return ({ quotation: p.quotationViewed, insurance: p.insuranceChosen, accept: p.quotationAccepted, understanding: p.understanding === 'Passed', marketing: p.marketingDone } as Record<View, boolean>)[key];
  }

  // Loads where the application stands and shows the first screen that is still to be done.
  private refresh(show?: View): void {
    this.api.getJson<StatusView>(`journey/applications/${this.id}/status`).subscribe({
      next: (s) => {
        this.status.set(s);
        const step = s.progress?.nextStep;
        if (step === 'agreement' || step === 'sign') { void this.router.navigate(['/applications', this.id, 'sign']); return; }
        const next: View = step === 'insurance' ? 'insurance' : step === 'accept' ? 'accept' : step === 'understanding' ? 'understanding' : step === 'marketing' ? 'marketing' : 'quotation';
        this.view.set(show ?? next);
        this.loadView(this.view());
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  private loadView(view: View): void {
    this.error.set(null);
    if (view === 'quotation' || view === 'accept') this.loadQuotation();
    if (view === 'insurance') this.api.getJson<InsuranceScreen>(`journey/applications/${this.id}/insurance`).subscribe({ next: (i) => this.insurance.set(i), error: (e: unknown) => this.error.set(apiError(e)) });
    if (view === 'understanding') this.api.getJson<UnderstandingView>(`loan-applications/${this.id}/understanding`).subscribe({ next: (c) => { this.check.set(c); this.answers.set(c.questions.map(() => -1)); }, error: (e: unknown) => this.error.set(apiError(e)) });
    if (view === 'marketing') this.api.getJson<MarketingScreen>(`journey/applications/${this.id}/marketing`).subscribe({
      next: (m) => { this.marketing.set(m); if (m.completed) this.mk.set({ telemarketing: m.telemarketing, listSharing: m.listSharing, massMessages: m.massMessages, limitIncreases: m.limitIncreases }); },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  private loadQuotation(): void {
    this.api.getJson<QuotationScreen>(`journey/applications/${this.id}/quotation`).subscribe({
      next: (q) => {
        this.quotation.set(q);
        this.readAll.set(!!q.viewedInFullAt);
        // Opening the quotation is recorded once.
        if (!this.opened && !q.expired) { this.opened = true; this.api.postJson(`journey/applications/${this.id}/quotation/opened`).subscribe({ error: () => undefined }); }
      },
      error: () => this.quotation.set(null),
    });
  }

  private run<T>(call: Observable<T>, done: (v: T) => void): void {
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    call.subscribe({ next: (v) => { this.busy.set(false); done(v); }, error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); } });
  }

  // ---- Quotation ----

  protected onScroll(event: Event): void {
    const el = event.target as HTMLElement;
    if (el.scrollTop + el.clientHeight >= el.scrollHeight - 8) this.readAll.set(true);
  }

  protected finishedReading(): void {
    this.run(this.api.postJson(`journey/applications/${this.id}/quotation/viewed`), () => this.refresh('insurance'));
  }

  protected newQuotation(): void {
    this.opened = false;
    this.run(this.api.postJson(`journey/applications/${this.id}/quotation/request`), () => this.refresh('quotation'));
  }

  protected download(): void {
    this.api.getBlob(`journey/applications/${this.id}/quotation/download`).subscribe({
      next: (blob) => saveBlob(blob, `quotation-${this.quotation()?.quotationNumber ?? this.id}.html`),
      error: (e: unknown) => void apiErrorFromBlob(e).then((m) => this.error.set(m)),
    });
  }

  // ---- Insurance ----

  protected saveInsurance(): void {
    const choice = this.insChoice();
    if (!choice) return;
    this.run(this.api.postJson<InsuranceOutcome>(`journey/applications/${this.id}/insurance`, {
      choice, cover: choice === 'LenderPolicy' ? this.insCover() : null, ownInsurer: this.ownInsurer(), ownPolicyNumber: this.ownPolicy(),
      ownCoverAmount: this.ownCover(), ownMonthlyPremium: this.ownPremium(), ownBenefitsConfirmed: this.ownConfirmed(),
    }), (o) => {
      this.opened = false;
      this.notice.set(o.message);
      // A new quotation has to be read and accepted again.
      this.refresh(o.newQuotationIssued ? 'quotation' : 'accept');
    });
  }

  protected accept(): void {
    this.run(this.api.postJson(`journey/applications/${this.id}/quotation/accept`), () => this.refresh('understanding'));
  }

  // ---- Understanding ----

  protected setAnswer(index: number, value: number): void {
    this.answers.update((a) => a.map((x, i) => (i === index ? value : x)));
  }

  protected sendAnswers(): void {
    this.run(this.api.postJson<UnderstandingView>(`loan-applications/${this.id}/understanding`, { answers: this.answers() }), (c) => {
      this.check.set(c);
      if (c.passed) this.refresh('marketing');
    });
  }

  // ---- Marketing ----

  protected setMk(key: string, value: boolean): void {
    this.mk.update((m) => ({ ...m, [key]: value }));
  }

  protected saveMarketing(): void {
    const m = this.mk();
    this.run(this.api.postJson<MarketingScreen>(`journey/applications/${this.id}/marketing`, m), () => void this.router.navigate(['/applications', this.id, 'sign']));
  }
}

export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const a = document.createElement('a');
  a.href = url;
  a.download = fileName;
  a.click();
  URL.revokeObjectURL(url);
}
