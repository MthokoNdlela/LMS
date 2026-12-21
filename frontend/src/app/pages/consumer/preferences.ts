import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { clearFormDraft, loadFormDraft, saveFormDraft } from '../../core/form-draft';
import { I18n, TranslatePipe } from '../../core/i18n';
import { CodeSent, ConsumerProfile, ConsumerWording, PreferenceKindName } from '../../core/models';

// 10.2: the choices the Act makes the consumer's. Each is stored with the wording shown and the time. Choices that
// decide where legal documents go need a fresh one-time code. What is typed into the address and contact boxes is kept on
// this device until it is saved; the security code is never kept.
@Component({
  selector: 'app-consumer-preferences',
  imports: [DatePipe, RouterLink, TranslatePipe],
  template: `
    <div class="page">
      <div class="page-header"><h1>{{ 'prefs.title' | t }}</h1><span class="sub">{{ 'prefs.sub' | t }}</span></div>
      <div role="alert">@if (error()) { <div class="alert error">{{ error() }}</div> }</div>
      <div role="status" aria-live="polite">@if (message()) { <div class="alert success">{{ message() }}</div> }</div>

      @if (profile(); as p) {
        @if (p.missing.length > 0) {
          <div class="alert warn" role="status">
            <strong>{{ 'prefs.todo' | t }}</strong>
            <ul>@for (m of p.missing; track m) { <li>{{ m }}</li> }</ul>
            @if (!p.mobileVerified || !p.emailVerified) { <a routerLink="/account/verify">{{ 'prefs.verifyLink' | t }}</a> }
          </div>
        }

        <section class="card" aria-labelledby="sec-title">
          <h2 id="sec-title">{{ 'prefs.security' | t }}</h2>
          <p class="muted">{{ 'prefs.securityText' | t }}</p>
          @if (stepToken()) {
            <p><span class="badge good">{{ 'prefs.checked' | t }}</span> {{ 'prefs.oneChange' | t }}</p>
          } @else if (stepSent()) {
            @if (stepTest()) { <p class="alert warn">{{ 'verify.testMode' | t }} <strong>{{ stepTest() }}</strong>.</p> }
            <div class="row">
              <input #scode inputmode="numeric" maxlength="6" [attr.aria-label]="'prefs.securityCode' | t" autocomplete="one-time-code" />
              <button class="btn primary" type="button" [disabled]="busy()" (click)="verifyStep(scode.value)">{{ 'prefs.checkCode' | t }}</button>
            </div>
          } @else {
            <button class="btn" type="button" [disabled]="busy()" (click)="startStep()">{{ 'prefs.sendCode' | t }}</button>
          }
        </section>

        <section class="card mt" aria-labelledby="lang-title">
          <h2 id="lang-title">{{ 'prefs.docLanguage' | t }}</h2>
          <p class="muted">{{ text('Language') }}</p>
          <div class="row">
            <select #lang [attr.aria-label]="'prefs.languageLabel' | t">@for (l of languages(); track l) { <option [value]="l" [selected]="l === p.language">{{ languageName(l) }}</option> }</select>
            <button class="btn" type="button" [disabled]="busy()" (click)="save('Language', { value: lang.value })">{{ 'common.save' | t }}</button>
          </div>
        </section>

        <section class="card mt" aria-labelledby="del-title">
          <h2 id="del-title">{{ 'prefs.delivery' | t }}</h2>
          <p class="muted">{{ text('DocumentDelivery') }}</p>
          <div class="row">
            <select #del [attr.aria-label]="'prefs.deliveryLabel' | t">
              @for (d of deliveries; track d.value) { <option [value]="d.value" [selected]="d.value === p.documentDelivery">{{ d.label | t }}</option> }
            </select>
            <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="save('DocumentDelivery', { value: del.value })">{{ 'common.save' | t }}</button>
          </div>
        </section>

        <section class="card mt" aria-labelledby="addr-title">
          <h2 id="addr-title">{{ 'prefs.address' | t }}</h2>
          <p class="muted">{{ text('NoticeAddress') }}</p>
          @if (p.noticeAddress) { <p>{{ 'prefs.now' | t }} <strong>{{ p.noticeAddress }}</strong></p> }
          <div class="form-grid">
            <div class="field"><label for="a1">{{ 'prefs.street' | t }}</label><input #a1 id="a1" autocomplete="address-line1" [value]="kept('a1')" (input)="keep('a1', a1.value)" /></div>
            <div class="field"><label for="a2">{{ 'prefs.suburb' | t }}</label><input #a2 id="a2" autocomplete="address-line2" [value]="kept('a2')" (input)="keep('a2', a2.value)" /></div>
            <div class="field"><label for="ac">{{ 'prefs.city' | t }}</label><input #ac id="ac" autocomplete="address-level2" [value]="kept('ac')" (input)="keep('ac', ac.value)" /></div>
            <div class="field"><label for="ap">{{ 'prefs.postal' | t }}</label><input #ap id="ap" autocomplete="postal-code" [value]="kept('ap')" (input)="keep('ap', ap.value)" /></div>
          </div>
          <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="save('NoticeAddress', { line1: a1.value, line2: a2.value, city: ac.value, postalCode: ap.value })">{{ 'prefs.saveAddress' | t }}</button>
        </section>

        <section class="card mt" aria-labelledby="mail-title">
          <h2 id="mail-title">{{ 'prefs.noticeEmail' | t }}</h2>
          <p class="muted">{{ text('NoticeEmail') }}</p>
          @if (p.noticeEmail) { <p>{{ 'prefs.now' | t }} <strong>{{ p.noticeEmail }}</strong></p> }
          <div class="row">
            <input #ne type="email" [attr.aria-label]="'prefs.noticeEmail' | t" [value]="p.noticeEmail ?? p.email" />
            <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="save('NoticeEmail', { value: ne.value })">{{ 'common.save' | t }}</button>
          </div>
        </section>

        <section class="card mt" aria-labelledby="s129-title">
          <h2 id="s129-title">{{ 'prefs.s129' | t }}</h2>
          <p class="muted">{{ text('Section129Delivery') }}</p>
          @if (p.section129 !== 'NotSet') { <p>{{ 'prefs.now' | t }} <strong>{{ p.section129 === 'RegisteredMail' ? ('prefs.s129Mail' | t) : (('prefs.s129PersonalNow' | t) + ' ' + p.section129Location) }}</strong></p> }
          <fieldset class="field">
            <legend>{{ 'prefs.myChoice' | t }}</legend>
            <label><input type="radio" name="s129" value="RegisteredMail" (change)="s129.set('RegisteredMail')" /> {{ 'prefs.s129Mail' | t }}</label>
            <label><input type="radio" name="s129" value="PersonalDelivery" (change)="s129.set('PersonalDelivery')" /> {{ 'prefs.s129Hand' | t }}</label>
          </fieldset>
          @if (s129() === 'PersonalDelivery') {
            <div class="field"><label for="loc">{{ 'prefs.place' | t }}</label><input #loc id="loc" [value]="kept('loc')" (input)="keep('loc', loc.value)" /></div>
            <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="save('Section129Delivery', { value: 'PersonalDelivery', location: loc.value })">{{ 'common.save' | t }}</button>
          } @else if (s129() === 'RegisteredMail') {
            <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="save('Section129Delivery', { value: 'RegisteredMail' })">{{ 'common.save' | t }}</button>
          }
        </section>

        <section class="card mt" aria-labelledby="contact-title">
          <h2 id="contact-title">{{ 'prefs.contact' | t }}</h2>
          <p>{{ p.mobile }} @if (p.mobileVerified) { <span class="badge good">{{ 'common.verified' | t }}</span> } &middot; {{ p.email }} @if (p.emailVerified) { <span class="badge good">{{ 'common.verified' | t }}</span> }</p>
          <div class="row">
            <input #nm type="tel" [placeholder]="'prefs.newMobile' | t" [attr.aria-label]="'prefs.newMobile' | t" [value]="kept('nm')" (input)="keep('nm', nm.value)" />
            <input #nem type="email" [placeholder]="'prefs.newEmail' | t" [attr.aria-label]="'prefs.newEmail' | t" [value]="kept('nem')" (input)="keep('nem', nem.value)" />
            <button class="btn" type="button" [disabled]="busy() || !stepToken()" (click)="changeContact(nm.value, nem.value)">{{ 'prefs.change' | t }}</button>
          </div>
          <p class="muted">{{ 'prefs.changeNote' | t }}</p>
        </section>

        <section class="card mt table-wrap">
          <h2>{{ 'prefs.history' | t }}</h2>
          @if (p.history.length === 0) { <div class="empty">{{ 'prefs.noHistory' | t }}</div> } @else {
            <table class="table">
              <caption class="sr-only">{{ 'prefs.history' | t }}</caption>
              <thead><tr><th scope="col">{{ 'prefs.when' | t }}</th><th scope="col">{{ 'prefs.choice' | t }}</th><th scope="col">{{ 'prefs.chose' | t }}</th><th scope="col">{{ 'prefs.version' | t }}</th></tr></thead>
              <tbody>@for (h of p.history; track h.recordedAt + h.kind) { <tr><td class="nowrap">{{ h.recordedAt | date: 'medium' }}</td><td>{{ label(h.kind) | t }}</td><td>{{ h.value }}{{ h.detail ? ' (' + h.detail + ')' : '' }}</td><td>{{ h.wordingVersion }}</td></tr> }</tbody>
            </table>
          }
        </section>
      } @else { <p>{{ 'common.loading' | t }}</p> }
    </div>
  `,
})
export class ConsumerPreferences implements OnInit {
  private readonly api = inject(Api);
  private readonly i18n = inject(I18n);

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
  private readonly drafts = signal<Record<string, string>>(loadFormDraft(localStorage, 'preferences') ?? {});

  protected readonly deliveries = [
    { value: 'Email', label: 'prefs.byEmail' }, { value: 'Sms', label: 'prefs.bySms' }, { value: 'Post', label: 'prefs.byPost' }, { value: 'InPerson', label: 'prefs.collect' },
  ];
  private readonly names: Record<PreferenceKindName, string> = {
    Language: 'prefs.kindLanguage', DocumentDelivery: 'prefs.kindDelivery', NoticeAddress: 'prefs.kindAddress', NoticeEmail: 'prefs.kindEmail', Section129Delivery: 'prefs.kindS129',
  };

  protected kept(name: string): string {
    return this.drafts()[name] ?? '';
  }

  protected keep(name: string, value: string): void {
    this.drafts.update((d) => ({ ...d, [name]: value }));
    saveFormDraft(localStorage, 'preferences', this.drafts());
  }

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
      next: (r) => { this.busy.set(false); this.stepSent.set(true); this.stepTest.set(r.testCode); this.message.set(this.i18n.t('prefs.codeSent', { to: r.sentTo })); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected verifyStep(code: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.postJson<{ token: string }>('consumer/step-up/verify', { code }).subscribe({
      next: (r) => { this.busy.set(false); this.stepToken.set(r.token); this.message.set(this.i18n.t('prefs.thanks')); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }

  protected save(kind: PreferenceKindName, fields: { value?: string; line1?: string; line2?: string; city?: string; postalCode?: string; location?: string }): void {
    this.run(this.api.putJson('consumer/preferences', { kind, ...fields, stepUpToken: this.stepToken() }), this.i18n.t('prefs.saved'));
  }

  protected changeContact(mobile: string, email: string): void {
    this.run(this.api.putJson('consumer/contact', { mobile: mobile || null, email: email || null, stepUpToken: this.stepToken() }), this.i18n.t('prefs.changed'));
  }

  // A security check works for one change, so it is cleared once a change has been saved.
  private run(call: Observable<unknown>, ok: string): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    call.subscribe({
      next: () => { this.busy.set(false); this.message.set(ok); this.stepToken.set(null); this.stepSent.set(false); this.drafts.set({}); clearFormDraft(localStorage, 'preferences'); this.load(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
