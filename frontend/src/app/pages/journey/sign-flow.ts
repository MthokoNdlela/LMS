import { DecimalPipe } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { apiError, apiErrorFromBlob } from '../../core/errors';
import { AgreementScreen, StatusView, allSectionsOpened } from '../../core/journey';
import { CodeSent } from '../../core/models';
import { IdleGuard } from './idle-guard';
import { saveBlob } from './offer-flow';

// 10.7: read the whole agreement, then sign it with an advanced electronic signature and a one-time code.
// A typed name or a tick box cannot sign the agreement, and the API refuses one even if this page is bypassed.
@Component({
  selector: 'app-sign-flow',
  imports: [RouterLink, DecimalPipe, IdleGuard],
  template: `
    <app-idle-guard />
    <div class="page">
      <div class="page-header"><h1>Your agreement</h1>@if (status(); as s) { <span class="sub">{{ s.applicationNumber }}</span> }</div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }} @if (needsPreferences()) { <a routerLink="/account/preferences">Go to my preferences</a> }</div> }

      @if (signed()) {
        <section class="card" aria-labelledby="done-title">
          <h2 id="done-title">Your agreement is signed</h2>
          <p role="status">Thank you. We have sent you a copy now, free of charge, the way you asked us to send your documents. A copy is also kept in your documents.</p>
          <div class="actions">
            @if (loanId()) { <a class="btn primary" [routerLink]="['/loans', loanId()]">See my loan</a> <a class="btn" [routerLink]="['/loans', loanId(), 'payout']">Set up my payout</a> }
            <a class="btn" [routerLink]="['/applications', id]">See my application</a>
          </div>
        </section>
      } @else if (agreement(); as a) {
        <section class="card" aria-labelledby="kt-title">
          <h2 id="kt-title">The main terms</h2>
          <p class="muted">This is a short summary. It does not replace the agreement below. It is the same as the quotation {{ a.keyTerms.quotationNumber }} you accepted.</p>
          <table class="table">
            <tbody>
              <tr><td>Amount you receive</td><td class="num">R{{ a.keyTerms.principal | number: '1.2-2' }}</td></tr>
              <tr><td>Number of monthly payments</td><td class="num">{{ a.keyTerms.termMonths }}</td></tr>
              <tr><td>Interest rate</td><td class="num">{{ a.keyTerms.monthlyRatePercent }}% a month</td></tr>
              <tr><td>Initiation fee (once)</td><td class="num">R{{ a.keyTerms.initiationFee | number: '1.2-2' }}</td></tr>
              <tr><td>Service fee</td><td class="num">R{{ a.keyTerms.serviceFeePerMonth | number: '1.2-2' }} a month</td></tr>
              @if (a.keyTerms.insurancePremiumPerMonth > 0) { <tr><td>Credit life insurance</td><td class="num">R{{ a.keyTerms.insurancePremiumPerMonth | number: '1.2-2' }} a month</td></tr> }
              <tr><td>First payment</td><td class="num">R{{ a.keyTerms.firstInstalment | number: '1.2-2' }}</td></tr>
              <tr><td><strong>Total cost of the loan</strong></td><td class="num"><strong>R{{ a.keyTerms.totalCostOfCredit | number: '1.2-2' }}</strong></td></tr>
              <tr><td><strong>You pay back in total</strong></td><td class="num"><strong>R{{ a.keyTerms.totalRepayable | number: '1.2-2' }}</strong></td></tr>
            </tbody>
          </table>
        </section>

        <section class="card mt" aria-labelledby="ag-title">
          <h2 id="ag-title">The full agreement {{ a.agreementNumber }}</h2>
          @if (a.isTest) { <div class="alert info">TEST: this is not a binding agreement.</div> }
          <p class="muted">Please open every section and read it. The Sign button works only after you have opened all {{ a.sections.length }} sections.</p>
          <p aria-live="polite"><strong>{{ opened().size }} of {{ a.sections.length }} sections opened.</strong></p>
          @for (s of a.sections; track $index; let i = $index) {
            <details class="section" (toggle)="onToggle(i, $event)">
              <summary>{{ s.title }}</summary>
              <pre class="document">{{ s.body }}</pre>
            </details>
          }
          <p class="muted"><button class="link" type="button" (click)="download()">Download a copy you can print or save as PDF</button></p>
        </section>

        <section class="card mt" aria-labelledby="sg-title">
          <h2 id="sg-title">Sign</h2>
          <p>{{ a.signatureNote }}</p>
          @if (!readAll()) {
            <p class="muted" role="status">Open every section of the agreement first.</p>
          } @else if (!token()) {
            @if (!codeSent()) {
              <p>First we check that it is you. We send a code to your cell phone, or to your email if your phone is not verified.</p>
              <div class="actions"><button class="btn" type="button" [disabled]="busy()" (click)="sendCode()">Send me a code</button></div>
            } @else {
              <p role="status">We sent a code to {{ sentTo() }}. It works for 10 minutes. Never share it with anyone.</p>
              @if (testCode()) { <p class="alert info">Test mode: no message is sent. Your code is <strong>{{ testCode() }}</strong>.</p> }
              <div class="row">
                <label for="code" class="muted">Code</label>
                <input #code id="code" inputmode="numeric" maxlength="6" autocomplete="one-time-code" />
                <button class="btn" type="button" [disabled]="busy()" (click)="verifyCode(code.value)">Check the code</button>
                <button class="btn" type="button" [disabled]="busy()" (click)="sendCode()">Send a new code</button>
              </div>
            }
          } @else {
            <p role="status"><span class="badge good">Checked</span> The code is correct. You can sign now.</p>
          }
          <div class="actions">
            <button class="btn primary" type="button" [disabled]="busy() || !canSign()" (click)="sign()">Sign the agreement</button>
          </div>
        </section>
      } @else if (!error()) { <p>Loading…</p> }
    </div>
  `,
  styles: `
    .section { border: 1px solid var(--border); border-radius: 8px; margin: 0 0 10px; padding: 4px 12px; }
    .section summary { cursor: pointer; font-weight: 600; min-height: 44px; display: flex; align-items: center; }
    .link { background: none; border: none; color: var(--primary); cursor: pointer; font: inherit; text-decoration: underline; min-height: 32px; }
    .btn { min-height: 44px; } input { min-height: 44px; }
  `,
})
export class SignFlow implements OnInit {
  private readonly api = inject(Api);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected id = 0;
  protected readonly status = signal<StatusView | null>(null);
  protected readonly agreement = signal<AgreementScreen | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly opened = signal<ReadonlySet<number>>(new Set());
  protected readonly viewedRecorded = signal(false);
  protected readonly codeSent = signal(false);
  protected readonly sentTo = signal('');
  protected readonly testCode = signal<string | null>(null);
  protected readonly token = signal<string | null>(null);
  protected readonly signed = signal(false);
  protected readonly loanId = signal<number | null>(null);
  protected readonly needsPreferences = computed(() => (this.error() ?? '').startsWith('Before you can sign'));
  protected readonly readAll = computed(() => {
    const a = this.agreement();
    return !!a && allSectionsOpened(this.opened(), a.sections.length) && this.viewedRecorded();
  });
  protected readonly canSign = computed(() => this.readAll() && !!this.token());

  ngOnInit(): void {
    this.id = Number(this.route.snapshot.paramMap.get('id'));
    this.api.getJson<StatusView>(`journey/applications/${this.id}/status`).subscribe({
      next: (s) => {
        this.status.set(s);
        if (s.state === 'Signed') { this.signed.set(true); this.loanId.set(s.loanId); return; }
        const step = s.progress?.nextStep;
        if (step !== 'agreement' && step !== 'sign') { void this.router.navigate(['/applications', this.id, 'offer']); return; }
        this.loadAgreement(step === 'agreement');
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  // The agreement is made on first visit, after the API has checked that every earlier step was done.
  private loadAgreement(create: boolean): void {
    const show = () => this.api.getJson<AgreementScreen>(`journey/applications/${this.id}/agreement`).subscribe({
      next: (a) => { this.agreement.set(a); this.viewedRecorded.set(!!a.viewedInFullAt); if (a.viewedInFullAt) this.opened.set(new Set(a.sections.map((_, i) => i))); },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
    if (!create) { show(); return; }
    this.api.postJson(`loan-applications/${this.id}/agreement`).subscribe({ next: () => show(), error: (e: unknown) => this.error.set(apiError(e)) });
  }

  protected onToggle(index: number, event: Event): void {
    if (!(event.target as HTMLDetailsElement).open) return;
    this.opened.update((s) => new Set([...s, index]));
    const a = this.agreement();
    if (a && !this.viewedRecorded() && allSectionsOpened(this.opened(), a.sections.length)) {
      this.api.postJson(`journey/applications/${this.id}/agreement/viewed`, { sectionsViewed: a.sections.length }).subscribe({
        next: () => this.viewedRecorded.set(true),
        error: (e: unknown) => this.error.set(apiError(e)),
      });
    }
  }

  private run<T>(call: Observable<T>, done: (v: T) => void): void {
    this.busy.set(true);
    this.error.set(null);
    call.subscribe({ next: (v) => { this.busy.set(false); done(v); }, error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); } });
  }

  protected download(): void {
    this.api.getBlob(`journey/applications/${this.id}/agreement/download`).subscribe({
      next: (blob) => saveBlob(blob, `agreement-${this.agreement()?.agreementNumber ?? this.id}.html`),
      error: (e: unknown) => void apiErrorFromBlob(e).then((m) => this.error.set(m)),
    });
  }

  protected sendCode(): void {
    this.run(this.api.postJson<CodeSent>('consumer/step-up/start'), (r) => { this.codeSent.set(true); this.sentTo.set(r.sentTo); this.testCode.set(r.testCode); });
  }

  protected verifyCode(code: string): void {
    this.run(this.api.postJson<{ token: string }>('consumer/step-up/verify', { code }), (r) => this.token.set(r.token));
  }

  protected sign(): void {
    this.run(this.api.postJson<{ id: number }>(`loan-applications/${this.id}/agreement/sign`, {
      method: 'AdvancedElectronic', stepUpToken: this.token(), device: navigator.userAgent.slice(0, 200),
    }), (loan) => { this.signed.set(true); this.loanId.set(loan.id); this.token.set(null); });
  }
}
