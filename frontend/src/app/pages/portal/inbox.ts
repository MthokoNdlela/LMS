import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';
import { InboxState } from '../../core/inbox-state';
import { InboxItem, InboxMessage, InboxPage, channelLabel, inboxKindLabel, unreadLabel } from '../../core/portal';

const PAGE = 50;

// 10.11: the consumer's communication centre. Every document and message we send is kept here with when it was sent,
// delivered and read. A courtesy copy of a legal notice says so: the notice itself is delivered the way the law requires.
@Component({
  selector: 'app-inbox',
  imports: [DatePipe, RouterLink],
  template: `
    <div class="page">
      <div class="page-header">
        <h1>My messages</h1>
        <span class="sub" aria-live="polite">{{ unreadText() }}</span>
        <span class="spacer"></span>
        <a class="btn" routerLink="/account/preferences">How we contact me</a>
        <a class="btn" routerLink="/account">Back to my account</a>
      </div>
      <p class="muted">Every statement, notice, reminder and letter we send you is kept here. You can change your email, cell phone number and how you want to hear from us on the preferences page.</p>

      <div aria-live="polite">
        @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
        @if (status()) { <div class="alert success" role="status">{{ status() }}</div> }
      </div>

      <div class="toolbar">
        <label class="check"><input type="checkbox" [checked]="unreadOnly()" (change)="setUnreadOnly($any($event.target).checked)" /> Show only messages I have not read</label>
        <label for="kind" class="muted">Kind</label>
        <select id="kind" (change)="setKind($any($event.target).value)">
          <option value="">All messages</option>
          @for (k of kinds; track k) { <option [value]="k">{{ label(k) }}</option> }
        </select>
        <span class="spacer"></span>
        <button class="btn" type="button" [disabled]="unread() === 0" (click)="readAll()">Mark everything as read</button>
      </div>

      <div class="inbox">
        <section aria-label="Message list">
          @if (loading()) {
            <p class="muted">Loading your messages...</p>
          } @else if (items().length === 0) {
            <div class="card empty">You have no messages here.</div>
          } @else {
            <ul class="list" role="list">
              @for (m of items(); track m.id) {
                <li>
                  <button type="button" class="item" [class.current]="current()?.id === m.id" [attr.aria-current]="current()?.id === m.id ? 'true' : null" (click)="open(m)">
                    <span class="line">
                      @if (!m.readAt) { <span class="badge warn">New</span> }
                      <strong [class.read]="!!m.readAt">{{ m.subject }}</strong>
                    </span>
                    <span class="muted small">{{ label(m.kind) }} - {{ m.createdAt | date: 'medium' }}@if (m.isCourtesyCopy) { - Courtesy copy }</span>
                    <span class="muted small">{{ m.preview }}</span>
                  </button>
                </li>
              }
            </ul>
            @if (items().length < total()) { <div class="actions"><button class="btn" type="button" (click)="more()">Show older messages</button></div> }
          }
        </section>

        <section aria-label="Message">
          @if (current(); as m) {
            <article class="card">
              <h2>{{ m.subject }}</h2>
              <p class="muted">
                {{ label(m.kind) }}. Sent {{ m.sentAt ? (m.sentAt | date: 'medium') : 'not yet' }} by {{ channel(m.channel) }}.
                @if (m.deliveredAt) { Delivered {{ m.deliveredAt | date: 'medium' }}. } @else { We have no delivery confirmation yet. }
                @if (m.readAt) { You read it {{ m.readAt | date: 'medium' }}. }
              </p>
              @if (m.isCourtesyCopy) {
                <div class="alert warn" role="note"><strong>This is a courtesy copy.</strong> {{ m.routeNote }}</div>
              } @else if (m.routeNote) {
                <div class="alert info" role="note">{{ m.routeNote }}</div>
              }
              <pre class="document">{{ m.body }}</pre>
              <div class="actions">
                <button class="btn" type="button" (click)="markUnread(m)">Mark as not read</button>
                <a class="btn" routerLink="/account">My documents and requests</a>
              </div>
            </article>
          } @else {
            <div class="card empty">Choose a message to read it.</div>
          }
        </section>
      </div>
    </div>
  `,
  styles: `
    .inbox { display: grid; grid-template-columns: minmax(260px, 380px) 1fr; gap: 16px; align-items: start; }
    @media (max-width: 800px) { .inbox { grid-template-columns: 1fr; } }
    .list { list-style: none; margin: 0; padding: 0; display: grid; gap: 6px; }
    .item { width: 100%; min-height: 44px; text-align: left; display: grid; gap: 2px; padding: 10px 12px; border: 1px solid var(--border); border-radius: 8px; background: var(--card); font: inherit; cursor: pointer; }
    .item:hover { background: #f8faff; }
    .item.current { border-color: var(--primary); box-shadow: inset 3px 0 0 var(--primary); }
    .line { display: flex; gap: 8px; align-items: center; }
    strong.read { font-weight: 400; }
    .small { font-size: 12px; }
    .btn { min-height: 44px; }
  `,
})
export class Inbox {
  private readonly api = inject(Api);
  private readonly state = inject(InboxState);

  protected readonly kinds = ['Statement', 'Notice', 'Reminder', 'ArrearsMessage', 'Receipt', 'Document', 'Confirmation', 'Alert', 'Marketing'];
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly status = signal<string | null>(null);
  protected readonly items = signal<InboxItem[]>([]);
  protected readonly total = signal(0);
  protected readonly unread = signal(0);
  protected readonly current = signal<InboxMessage | null>(null);
  protected readonly unreadOnly = signal(false);
  protected readonly kind = signal('');
  protected readonly label = inboxKindLabel;
  protected readonly channel = channelLabel;

  constructor() {
    this.load(true);
  }

  protected unreadText(): string {
    return unreadLabel(this.unread());
  }

  private load(reset: boolean): void {
    const skip = reset ? 0 : this.items().length;
    this.api.getJson<InboxPage>('portal/inbox', { unreadOnly: this.unreadOnly(), kind: this.kind() || null, skip, take: PAGE }).subscribe({
      next: (page) => {
        this.items.set(reset ? page.items : [...this.items(), ...page.items]);
        this.total.set(page.total);
        this.unread.set(page.unread);
        this.state.unread.set(page.unread);
        this.loading.set(false);
      },
      error: (e: unknown) => { this.error.set(apiError(e)); this.loading.set(false); },
    });
  }

  protected setUnreadOnly(value: boolean): void {
    this.unreadOnly.set(value);
    this.load(true);
  }

  protected setKind(value: string): void {
    this.kind.set(value);
    this.load(true);
  }

  protected more(): void {
    this.load(false);
  }

  // Opening a message marks it read.
  protected open(item: InboxItem): void {
    this.error.set(null);
    this.status.set(null);
    this.api.getJson<InboxMessage>(`portal/inbox/${item.id}`).subscribe({
      next: (m) => {
        this.current.set(m);
        if (!item.readAt) {
          this.items.update((all) => all.map((x) => (x.id === m.id ? { ...x, readAt: m.readAt } : x)));
          this.unread.update((n) => Math.max(0, n - 1));
          this.state.unread.set(this.unread());
        }
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected markUnread(m: InboxMessage): void {
    this.api.postJson<InboxMessage>(`portal/inbox/${m.id}/unread`).subscribe({
      next: (r) => {
        this.current.set(r);
        this.items.update((all) => all.map((x) => (x.id === r.id ? { ...x, readAt: null } : x)));
        this.load(true);
        this.status.set('Marked as not read.');
      },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected readAll(): void {
    this.api.postJson<{ marked: number }>('portal/inbox/read-all').subscribe({
      next: (r) => { this.status.set(r.marked === 1 ? '1 message marked as read.' : `${r.marked} messages marked as read.`); this.load(true); },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }
}
