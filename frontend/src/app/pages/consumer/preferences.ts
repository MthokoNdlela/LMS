import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { CodeSent, ConsumerProfile, ConsumerWording, PreferenceKindName } from '../../core/models';

// 10.2: the choices the Act makes the consumer's. Each is stored with the wording shown and the time. Choices that
// decide where legal documents go need a fresh one-time code.
@Component({
  selector: 'app-consumer-preferences',
  imports: [DatePipe, RouterLink],
  template: `
    <div class="page">
      <div class="page-header"><h1>My details and preferences</h1><span class="sub">You can change these at any time. We keep a record of every choice.</span></div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (message()) { <div class="alert success" role="status">{{ message() }}</div> }

      @if (profile(); as p) {
        @if (p.missing.length > 0) {
          <div class="alert warn" role="status">
            <strong>Still to do before you can sign an agreement</strong>
            <ul>@for (m of p.missing; track m) { <li>{{ m }}</li> }</ul>
            @if (!p.mobileVerified || !p.emailVerified) { <a routerLink="/account/verify">Verify my contact details</a> }
          </div>
        }

        <section class="card" aria-labelledby="sec-title">
          <h2 id="sec-title">Security check</h2>
          <p class="muted">To change where your documents and notices go, we first check it is you with a code we send to your cell phone.</p>
          @if (stepToken()) {
            <p><span class="badge good">Checked</span> You can make one change now.</p>
          } @else if (stepSent()) {
            @if (stepTest()) { <p class="alert warn">Test mode: no message is sent. Your code is <strong>{{ stepTest() }}</strong>.</p> }
            <div class="row">
              <input #scode inputmode="numeric" maxlength="6" aria-label="Security code" autocomplete="one-time-code" />
              <button class="btn primary" type="button" [disabled]="busy()" (click)="verifyStep(scode.value)">Check the code</button>
            </div>
          } @else {
            <button class="btn" type="button" [disabled]="busy()" (click)="startStep()">Send me a security code</button>
          }
        </section>

        <section class="card mt" aria-labelledby="lang-title">
          <h2 id="lang-title">Language for my documents</h2>
          <p class="muted">{{ text('Language') }}</p>
          <div class="row">
            <select #lang aria-label="Language">@for (l of languages(); track l) { <option [value]="l" [selected]="l === p.language">{{ languageName(l) }}</option> }</select>
            <button class="btn" type="button" [disabled]="busy()" (click)="save('Language', { value: lang.value })">Save</button>
          </div>
        </section>

        <section class="card mt" aria-labelledby="del-title">
          <h2 id="del-title">How I receive my documents</h2>
          <p class="muted">{{ text('DocumentDelivery') }}</p>
          <div class="row">
            <select #del aria-label="Delivery method">
              @for (d of deliveries; track d.value) { <option [value]="d.value" [selected]="d.value === p.documentDelivery">{{ d.label }}</option> }
            </select>
            <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="save('DocumentDelivery', { value: del.value })">Save</button>
          </div>
        </section>

        <section class="card mt" aria-labelledby="addr-title">
          <h2 id="addr-title">My address for notices</h2>
          <p class="muted">{{ text('NoticeAddress') }}</p>
          @if (p.noticeAddress) { <p>Now: <strong>{{ p.noticeAddress }}</strong></p> }
          <div class="form-grid">
            <div class="field"><label for="a1">Street address</label><input #a1 id="a1" autocomplete="address-line1" /></div>
            <div class="field"><label for="a2">Suburb (optional)</label><input #a2 id="a2" autocomplete="address-line2" /></div>
            <div class="field"><label for="ac">Town or city</label><input #ac id="ac" autocomplete="address-level2" /></div>
            <div class="field"><label for="ap">Postal code</label><input #ap id="ap" autocomplete="postal-code" /></div>
          </div>
          <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="save('NoticeAddress', { line1: a1.value, line2: a2.value, city: ac.value, postalCode: ap.value })">Save address</button>
        </section>

        <section class="card mt" aria-labelledby="mail-title">
          <h2 id="mail-title">Email for notices</h2>
          <p class="muted">{{ text('NoticeEmail') }}</p>
          @if (p.noticeEmail) { <p>Now: <strong>{{ p.noticeEmail }}</strong></p> }
          <div class="row">
            <input #ne type="email" aria-label="Email for notices" [value]="p.noticeEmail ?? p.email" />
            <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="save('NoticeEmail', { value: ne.value })">Save</button>
          </div>
        </section>

        <section class="card mt" aria-labelledby="s129-title">
          <h2 id="s129-title">If I fall behind: how to deliver a default notice</h2>
          <p class="muted">{{ text('Section129Delivery') }}</p>
          @if (p.section129 !== 'NotSet') { <p>Now: <strong>{{ p.section129 === 'RegisteredMail' ? 'Registered mail to my address for notices' : 'Personal delivery to: ' + p.section129Location }}</strong></p> }
          <fieldset class="field">
            <legend>My choice</legend>
            <label><input type="radio" name="s129" value="RegisteredMail" (change)="s129.set('RegisteredMail')" /> Registered mail to my address for notices</label>
            <label><input type="radio" name="s129" value="PersonalDelivery" (change)="s129.set('PersonalDelivery')" /> Hand delivery to an adult at a place I name</label>
          </fieldset>
          @if (s129() === 'PersonalDelivery') {
            <div class="field"><label for="loc">The place</label><input #loc id="loc" /></div>
            <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="save('Section129Delivery', { value: 'PersonalDelivery', location: loc.value })">Save</button>
          } @else if (s129() === 'RegisteredMail') {
            <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="save('Section129Delivery', { value: 'RegisteredMail' })">Save</button>
          }
        </section>

        <section class="card mt" aria-labelledby="contact-title">
          <h2 id="contact-title">My cell phone and email</h2>
          <p>{{ p.mobile }} @if (p.mobileVerified) { <span class="badge good">Verified</span> } &middot; {{ p.email }} @if (p.emailVerified) { <span class="badge good">Verified</span> }</p>
          <div class="row">
            <input #nm type="tel" placeholder="New cell phone number" aria-label="New cell phone number" />
            <input #nem type="email" placeholder="New email address" aria-label="New email address" />
            <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="changeContact(nm.value, nem.value)">Change</button>
          </div>
          <p class="muted">A changed number or address must be verified again with a new code.</p>
        </section>

        <section class="card mt table-wrap">
          <h2>My choices so far</h2>
          @if (p.history.length === 0) { <div class="empty">You have not made any choices yet.</div> } @else {
            <table class="table">
              <thead><tr><th>When</th><th>Choice</th><th>What I chose</th><th>Wording version</th></tr></thead>
              <tbody>@for (h of p.history; track h.recordedAt + h.kind) { <tr><td class="nowrap">{{ h.recordedAt | date: 'medium' }}</td><td>{{ label(h.kind) }}</td><td>{{ h.value }}{{ h.detail ? ' (' + h.detail + ')' : '' }}</td><td>{{ h.wordingVersion }}</td></tr> }</tbody>
            </table>
          }
        </section>
      } @else { <p>Loading…</p> }
    </div>
  `,
})
export class ConsumerPreferences implements OnInit {
  private readonly api = inject(Api);

  protected readonly profile = signal<ConsumerProfile | null>(null);
  protected readonly wording = signal<ConsumerWording[]>([]);
  protected readonly languages = signal<string[]>(['en']);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  protected readonly stepSent = signal(false);
  protected readonly stepTest = signal<string | null>(null);
  protected readonly stepToken = signal<string | null>(null);
  protected readonly s129 = signal<'RegisteredMail' | 'PersonalDelivery' | null>(null);

  protected readonly deliveries = [
    { value: 'Email', label: 'By email' }, { value: 'Sms', label: 'By SMS' }, { value: 'Post', label: 'By post' }, { value: 'InPerson', label: 'I will collect them' },
  ];
  private readonly names: Record<PreferenceKindName, string> = {
    Language: 'Language', DocumentDelivery: 'How I receive documents', NoticeAddress: 'Address for notices', NoticeEmail: 'Email for notices', Section129Delivery: 'Default notice delivery',
  };

  ngOnInit(): void {
    this.load();
    this.api.getJson<ConsumerWording[]>('consumer/wording').subscribe({ next: (v) => this.wording.set(v) });
    this.api.getJson<string[]>('consumer/languages').subscribe({ next: (v) => this.languages.set(v) });
  }

  private load(): void {
    this.api.getJson<ConsumerProfile>('consumer/profile').subscribe({ next: (p) => this.profile.set(p), error: (e) => this.error.set(apiError(e)) });
  }

  protected text(kind: PreferenceKindName): string {
    return this.wording().find((w) => w.kind === kind)?.text ?? '';
  }

  protected label(kind: PreferenceKindName): string {
    return this.names[kind] ?? kind;
  }

  protected languageName(code: string): string {
    return ({ en: 'English', zu: 'isiZulu', af: 'Afrikaans', xh: 'isiXhosa', st: 'Sesotho' } as Record<string, string>)[code] ?? code;
  }

  protected startStep(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.postJson<CodeSent>('consumer/step-up/start').subscribe({
      next: (r) => { this.busy.set(false); this.stepSent.set(true); this.stepTest.set(r.testCode); this.message.set(`We sent a code to ${r.sentTo}.`); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected verifyStep(code: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.postJson<{ token: string }>('consumer/step-up/verify', { code }).subscribe({
      next: (r) => { this.busy.set(false); this.stepToken.set(r.token); this.message.set('Thank you. You can make a change now.'); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected save(kind: PreferenceKindName, fields: { value?: string; line1?: string; line2?: string; city?: string; postalCode?: string; location?: string }): void {
    this.run(this.api.putJson('consumer/preferences', { kind, ...fields, stepUpToken: this.stepToken() }), 'Saved. We have kept a record of your choice.');
  }

  protected changeContact(mobile: string, email: string): void {
    this.run(this.api.putJson('consumer/contact', { mobile: mobile || null, email: email || null, stepUpToken: this.stepToken() }), 'Changed. Please verify the new details.');
  }

  // A security check works for one change, so it is cleared once a change has been saved.
  private run(call: Observable<unknown>, ok: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: () => { this.busy.set(false); this.message.set(ok); this.stepToken.set(null); this.stepSent.set(false); this.load(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
