import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { Api } from '../../core/api';
import { apiError } from '../../core/errors';

interface InformationRequest { id: number; requestedAt: string; dueOn: string; status: string; answeredAt: string | null }

// 10.13 privacy: the consumer asks for the information we hold about them. The request starts a timer, and our compliance
// officer prepares the answer.
@Component({
  selector: 'app-my-information',
  imports: [DatePipe],
  template: `
    <div class="page">
      <div class="page-header"><h1>My information</h1><span class="sub">You can ask us for the personal information we hold about you.</span></div>
      @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
      @if (message()) { <div class="alert success" role="status">{{ message() }}</div> }

      <section class="card" aria-labelledby="ask-title">
        <h2 id="ask-title">Ask for my information</h2>
        <p>We will prepare a copy of what we hold about you and tell you when it is ready. It costs nothing. You can have one request open at a time.</p>
        <p class="muted">We will never ask for your bank PIN, your online banking password or your bank card.</p>
        <button class="btn primary" type="button" [disabled]="busy()" (click)="ask()">Ask for my information</button>
      </section>

      <section class="card mt table-wrap" aria-labelledby="list-title">
        <h2 id="list-title">My requests</h2>
        @if (items().length === 0) { <div class="empty">You have not asked yet.</div> } @else {
          <table class="table">
            <thead><tr><th>Asked on</th><th>We will answer by</th><th>Status</th></tr></thead>
            <tbody>
              @for (r of items(); track r.id) {
                <tr>
                  <td class="nowrap">{{ r.requestedAt | date: 'mediumDate' }}</td>
                  <td>{{ r.dueOn }}</td>
                  <td>{{ r.status === 'Answered' ? 'Answered on ' + (r.answeredAt | date: 'mediumDate') : 'We are working on it' }}</td>
                </tr>
              }
            </tbody>
          </table>
        }
      </section>
    </div>
  `,
})
export class MyInformation implements OnInit {
  private readonly api = inject(Api);

  protected readonly items = signal<InformationRequest[]>([]);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  private load(): void {
    this.api.getJson<InformationRequest[]>('portal/information-requests').subscribe({ next: (v) => this.items.set(v), error: (e) => this.error.set(apiError(e)) });
  }

  protected ask(): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    this.api.postJson('portal/information-requests').subscribe({
      next: () => { this.busy.set(false); this.message.set('We have your request. We will tell you when your information is ready.'); this.load(); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
