import { DatePipe } from '@angular/common';
import { Component, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { blankToNull } from '../../core/format';
import { DebitOrderScreen } from '../../core/payments';
import { LibraryItem, LibraryResponse, MarketingChoices, PortalRequest, RESTRUCTURE_CHOICES, RequestOptions, RequestResult, dueText } from '../../core/portal';
import { StepUp } from '../../shared/step-up';

interface Outcome { ok: boolean; text: string }

// 10.9: the rights the Act gives the consumer, as forms. Each one starts the matching case and timer in the back office, is
// confirmed in writing through the chosen channel, and shows up in the list below with its status and due date.
@Component({
  selector: 'app-account-requests',
  imports: [DatePipe, RouterLink, StepUp],
  template: `
    <div class="card">
      <h3>Ask us for something</h3>
      <p class="muted">You do not need to phone us. Every request is free. We confirm each one in writing, in the way you chose to receive documents.</p>
    </div>

    <section class="card mt" aria-labelledby="f-balance">
      <h3 id="f-balance">Balance or period statement</h3>
      <div class="form-grid">
        <div class="field"><label for="bal-from">From (optional)</label><input #balFrom id="bal-from" type="date" /></div>
        <div class="field"><label for="bal-to">To (optional)</label><input #balTo id="bal-to" type="date" /></div>
      </div>
      <div class="actions"><button class="btn primary" type="button" [disabled]="busy() === 'balance'" (click)="send('balance', 'balance', { loanId: loanId(), from: blank(balFrom.value), to: blank(balTo.value) })">Send me a statement</button></div>
      <div aria-live="polite">@if (results()['balance']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }</div>
    </section>

    <section class="card mt" aria-labelledby="f-settle">
      <h3 id="f-settle">Settlement statement</h3>
      <p class="muted">This is the amount that settles the loan on the day you choose. We hold the amount for 5 business days.</p>
      <div class="field"><label for="set-date">Settle on (optional, up to 30 days from today)</label><input #setDate id="set-date" type="date" /></div>
      <div class="actions"><button class="btn primary" type="button" [disabled]="busy() === 'settlement'" (click)="send('settlement', 'settlement', { loanId: loanId(), date: blank(setDate.value) })">Send me a settlement statement</button></div>
      <div aria-live="polite">@if (results()['settlement']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }</div>
    </section>

    <section class="card mt" aria-labelledby="f-dispute">
      <h3 id="f-dispute">Dispute an entry on my account</h3>
      <div class="field"><label for="dis-why">Which entry, and why is it wrong?</label><textarea #disWhy id="dis-why" rows="3" maxlength="2000"></textarea></div>
      <div class="field"><label for="dis-amount">Amount you dispute in rand (optional)</label><input #disAmount id="dis-amount" inputmode="decimal" /></div>
      <p class="muted">We will answer you in writing within the time the law allows.</p>
      <div class="actions"><button class="btn primary" type="button" [disabled]="busy() === 'dispute'" (click)="send('dispute', 'dispute', { loanId: loanId(), reasons: disWhy.value, entryIds: [], disputedAmount: amount(disAmount.value) })">Send my dispute</button></div>
      <div aria-live="polite">@if (results()['dispute']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }</div>
    </section>

    <section class="card mt" aria-labelledby="f-reasons">
      <h3 id="f-reasons">Reasons for a refused application</h3>
      @if (declined().length === 0) {
        <p class="muted">You have no refused applications.</p>
      } @else {
        <div class="field">
          <label for="rea-app">Which application?</label>
          <select #reaApp id="rea-app">@for (a of declined(); track a.id) { <option [value]="a.id">{{ a.number }}</option> }</select>
        </div>
        <div class="actions"><button class="btn primary" type="button" [disabled]="busy() === 'reasons'" (click)="send('reasons', 'reasons', { applicationId: num(reaApp.value) })">Tell me the reason in writing</button></div>
      }
      <div aria-live="polite">@if (results()['reasons']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }</div>
    </section>

    <section class="card mt" aria-labelledby="f-copy">
      <h3 id="f-copy">Replacement copy of a document</h3>
      <p class="muted">You get one free copy of each document a year, sent to you the way you chose. You can always download a document yourself, as often as you like.</p>
      @if (docs().length === 0) {
        <p class="muted">You have no documents yet.</p>
      } @else {
        <div class="field">
          <label for="copy-doc">Which document?</label>
          <select #copyDoc id="copy-doc">@for (d of docs(); track d.key) { <option [value]="d.key">{{ d.title }} ({{ d.reference }})</option> }</select>
        </div>
        <div class="actions"><button class="btn primary" type="button" [disabled]="busy() === 'copy'" (click)="send('copy', 'copy', { documentKey: copyDoc.value })">Send me a copy</button></div>
      }
      <div aria-live="polite">@if (results()['copy']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }</div>
    </section>

    <section class="card mt" aria-labelledby="f-details">
      <h3 id="f-details">My address or how you send me documents</h3>
      <p class="muted">These choices decide where your legal documents go, so we first check it is you with a code. Your other contact details and preferences are on <a routerLink="/account/preferences">My details and preferences</a>.</p>
      @if (!stepToken()) {
        <app-step-up (verified)="stepToken.set($event)" />
      } @else {
        <p><span class="badge good">Checked</span> You can make one change now.</p>
        <fieldset class="field">
          <legend>How do you want to receive documents?</legend>
          <div class="row">
            <select #delivery aria-label="How you receive documents">
              <option value="Email">Email</option><option value="Sms">SMS</option><option value="Post">Post</option><option value="InPerson">I will collect them</option>
            </select>
            <button class="btn" type="button" [disabled]="busy() === 'details'" (click)="sendPreference({ kind: 'DocumentDelivery', value: delivery.value })">Save</button>
          </div>
        </fieldset>
        <fieldset class="field">
          <legend>My address for notices</legend>
          <div class="form-grid">
            <div class="field"><label for="ad1">Street address</label><input #ad1 id="ad1" autocomplete="address-line1" /></div>
            <div class="field"><label for="ad2">Suburb (optional)</label><input #ad2 id="ad2" autocomplete="address-line2" /></div>
            <div class="field"><label for="adc">Town or city</label><input #adc id="adc" autocomplete="address-level2" /></div>
            <div class="field"><label for="adp">Postal code</label><input #adp id="adp" autocomplete="postal-code" /></div>
          </div>
          <div class="actions"><button class="btn" type="button" [disabled]="busy() === 'details'" (click)="sendPreference({ kind: 'NoticeAddress', line1: ad1.value, line2: ad2.value, city: adc.value, postalCode: adp.value })">Save my address</button></div>
        </fieldset>
      }
      <div aria-live="polite">@if (results()['details']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }</div>
    </section>

    <section class="card mt" aria-labelledby="f-marketing">
      <h3 id="f-marketing">Marketing choices</h3>
      <p class="muted">Nothing is chosen for you. Tick only what you do not want.</p>
      <fieldset class="field">
        <legend>I do not want:</legend>
        <label class="check"><input #m1 type="checkbox" [checked]="marketing().optOutTelemarketing" /> To be phoned to be sold something</label>
        <label class="check"><input #m2 type="checkbox" [checked]="marketing().optOutListSharing" /> My details shared with other companies</label>
        <label class="check"><input #m3 type="checkbox" [checked]="marketing().optOutMassMessages" /> Marketing emails or SMS messages</label>
        <label class="check"><input #m4 type="checkbox" [checked]="marketing().declineLimitIncreases" /> Offers to increase my credit limit</label>
      </fieldset>
      <div class="actions"><button class="btn primary" type="button" [disabled]="busy() === 'marketing'" (click)="send('marketing', 'marketing', { optOutTelemarketing: m1.checked, optOutListSharing: m2.checked, optOutMassMessages: m3.checked, declineLimitIncreases: m4.checked })">Save my choices</button></div>
      <div aria-live="polite">@if (results()['marketing']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }</div>
    </section>

    <section class="card mt" aria-labelledby="f-debit">
      <h3 id="f-debit">Debit order</h3>
      @if (debit(); as d) {
        @if (d.authorityId) {
          <p>You have a debit order on account <strong>{{ d.accountMasked }}</strong> at {{ d.bankName }}. We only take what is due, never more than R{{ d.maxAmount }}.</p>
          <div class="field"><label for="do-why">Why are you cancelling? (optional)</label><input #doWhy id="do-why" maxlength="300" /></div>
          <div class="actions"><button class="btn danger" type="button" [disabled]="busy() === 'debitcancel'" (click)="send('debitcancel', 'debit-order/cancel', { loanId: loanId(), reason: doWhy.value })">Cancel my debit order</button></div>
          <p class="muted">Your instalments are still due if you cancel. You can pay on the website at no cost.</p>
        } @else {
          <p>You do not have a debit order on this loan.</p>
        }
        @if (d.accountReady) {
          <h4>Set up a new debit order, or change it</h4>
          <pre class="document">{{ d.wordingText }}</pre>
          <label class="check"><input #doAgree type="checkbox" /> I have read this and I agree.</label>
          @if (!stepToken()) {
            <app-step-up (verified)="stepToken.set($event)" />
          } @else {
            <p><span class="badge good">Checked</span></p>
            <div class="actions"><button class="btn primary" type="button" [disabled]="busy() === 'debitchange' || !doAgree.checked" (click)="sendDebitChange(d.wordingVersion, doAgree.checked)">Save my debit order</button></div>
          }
        } @else {
          <p class="muted">{{ d.accountProblem }} <a routerLink="/account/bank">My bank account</a></p>
        }
      }
      <div aria-live="polite">
        @if (results()['debitcancel']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }
        @if (results()['debitchange']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }
      </div>
    </section>

    <section class="card mt" aria-labelledby="f-review">
      <h3 id="f-review">Tell us about a debt review</h3>
      <p class="muted">If you have applied to a debt counsellor for debt review, tell us. We pause collection contact while we check the details with your counsellor. You can still pay.</p>
      <div class="form-grid">
        <div class="field"><label for="dr-name">Name of your debt counsellor</label><input #drName id="dr-name" maxlength="200" /></div>
        <div class="field"><label for="dr-contact">Their phone number or email (optional)</label><input #drContact id="dr-contact" maxlength="200" /></div>
        <div class="field"><label for="dr-date">Date you applied</label><input #drDate id="dr-date" type="date" /></div>
      </div>
      <div class="actions"><button class="btn primary" type="button" [disabled]="busy() === 'debtreview'" (click)="send('debtreview', 'debt-review', { counsellorName: drName.value, counsellorContact: blank(drContact.value), appliedOn: blank(drDate.value) })">Tell you about my debt review</button></div>
      <div aria-live="polite">@if (results()['debtreview']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }</div>
    </section>

    <section class="card mt" aria-labelledby="f-complaint">
      <h3 id="f-complaint">Make a complaint</h3>
      <div class="field">
        <label for="cm-cat">What is it about?</label>
        <select #cmCat id="cm-cat">@for (c of categories(); track c) { <option [value]="c">{{ c }}</option> }</select>
      </div>
      <div class="field"><label for="cm-text">Tell us what went wrong</label><textarea #cmText id="cm-text" rows="3" maxlength="4000"></textarea></div>
      <div class="actions"><button class="btn primary" type="button" [disabled]="busy() === 'complaint'" (click)="send('complaint', 'complaint', { loanId: loanId(), category: cmCat.value, description: cmText.value })">Send my complaint</button></div>
      <div aria-live="polite">@if (results()['complaint']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }</div>
    </section>

    <section class="card mt" aria-labelledby="f-restructure">
      <h3 id="f-restructure">Ask for a change to the loan</h3>
      <p class="muted">You can ask for more time or a smaller instalment. This is only a request. A credit officer looks at it, and nothing in your agreement changes unless we both agree in writing. The interest rate and fees are set by your agreement and the law.</p>
      <div class="field">
        <label for="rs-what">What would help you?</label>
        <select #rsWhat id="rs-what">@for (c of restructureChoices; track c.value) { <option [value]="c.value">{{ c.label }}</option> }</select>
      </div>
      <div class="field"><label for="rs-why">Tell us about your situation</label><textarea #rsWhy id="rs-why" rows="3" maxlength="2000"></textarea></div>
      <div class="actions"><button class="btn primary" type="button" [disabled]="busy() === 'restructure'" (click)="send('restructure', 'restructure', { loanId: loanId(), subject: rsWhat.value, description: rsWhy.value })">Send my request</button></div>
      <div aria-live="polite">@if (results()['restructure']; as r) { <div [class]="'alert ' + (r.ok ? 'success' : 'error')" role="status">{{ r.text }}</div> }</div>
    </section>

    <section class="card mt" aria-labelledby="f-list">
      <h3 id="f-list">My requests</h3>
      @if (requests().length === 0) {
        <div class="empty">You have not made any requests.</div>
      } @else {
        <div class="table-wrap">
          <table class="table">
            <caption class="muted">Every request you made, with where it stands and when we must answer</caption>
            <thead><tr><th scope="col">Request</th><th scope="col">Reference</th><th scope="col">Loan</th><th scope="col">Status</th><th scope="col">When we answer</th><th scope="col">Made on</th></tr></thead>
            <tbody>
              @for (r of requests(); track r.kind + r.id) {
                <tr [class.overdue]="r.overdue">
                  <th scope="row">{{ r.title }}<div class="muted">{{ r.detail }}</div></th>
                  <td>{{ r.reference }}</td><td>{{ r.loanNumber ?? '-' }}</td><td>{{ r.status }}</td>
                  <td>{{ due(r) }}</td><td>{{ r.requestedAt | date: 'mediumDate' }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </section>
  `,
  styles: `.btn { min-height: 44px; } input, select, textarea { min-height: 44px; } textarea { min-height: 88px; }`,
})
export class AccountRequests {
  private readonly api = inject(Api);

  readonly loanId = input.required<number>();
  readonly declined = input<{ id: number; number: string }[]>([]);

  protected readonly restructureChoices = RESTRUCTURE_CHOICES;
  protected readonly busy = signal<string | null>(null);
  protected readonly results = signal<Record<string, Outcome>>({});
  protected readonly requests = signal<PortalRequest[]>([]);
  protected readonly docs = signal<LibraryItem[]>([]);
  protected readonly categories = signal<string[]>([]);
  protected readonly marketing = signal<MarketingChoices>({ optOutTelemarketing: false, optOutListSharing: false, optOutMassMessages: false, declineLimitIncreases: false, chosenAt: null });
  protected readonly debit = signal<DebitOrderScreen | null>(null);
  protected readonly stepToken = signal<string | null>(null);
  protected readonly blank = blankToNull;
  protected readonly num = (value: string): number => Number(value);

  constructor() {
    this.api.getJson<RequestOptions>('portal/requests/options').subscribe({ next: (o) => this.categories.set(o.complaintCategories), error: () => undefined });
    this.api.getJson<LibraryResponse>('portal/documents').subscribe({ next: (r) => this.docs.set(r.items), error: () => undefined });
    this.api.getJson<MarketingChoices>('portal/marketing').subscribe({ next: (m) => this.marketing.set(m), error: () => undefined });
    this.reload();
  }

  private reload(): void {
    this.api.getJson<PortalRequest[]>('portal/requests').subscribe({ next: (r) => this.requests.set(r), error: () => undefined });
    this.api.getJson<DebitOrderScreen>(`portal/loans/${this.loanId()}/debit-order`).subscribe({ next: (d) => this.debit.set(d), error: () => this.debit.set(null) });
  }

  protected due(r: PortalRequest): string {
    return dueText(r.dueOn, r.overdue);
  }

  protected amount(text: string): number {
    const n = parseFloat(text.replace(/\s/g, '').replace(',', '.').replace(/^R/i, ''));
    return Number.isFinite(n) && n > 0 ? n : 0;
  }

  protected send(form: string, path: string, body: unknown): void {
    this.busy.set(form);
    this.setResult(form, null);
    this.api.postJson<RequestResult>(`portal/requests/${path}`, body).subscribe({
      next: (r) => { this.busy.set(null); this.setResult(form, { ok: true, text: `${r.message} Reference ${r.reference}.${r.confirmationSent ? ' We also confirmed it in writing.' : ''}` }); this.reload(); },
      error: (e: unknown) => { this.busy.set(null); this.setResult(form, { ok: false, text: apiError(e) }); },
    });
  }

  protected sendPreference(change: Record<string, string>): void {
    const token = this.stepToken();
    this.send('details', 'preference', { ...change, stepUpToken: token });
    this.stepToken.set(null);
  }

  protected sendDebitChange(wordingVersion: string, agreed: boolean): void {
    const token = this.stepToken();
    this.send('debitchange', 'debit-order/change', { loanId: this.loanId(), agreed, wordingVersion, stepUpToken: token });
    this.stepToken.set(null);
  }

  private setResult(form: string, outcome: Outcome | null): void {
    this.results.update((all) => {
      const next = { ...all };
      if (outcome) next[form] = outcome; else delete next[form];
      return next;
    });
  }
}
