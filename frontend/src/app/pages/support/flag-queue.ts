import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api } from '../../core/api';
import { AuthService } from '../../core/auth.service';
import { apiError } from '../../core/errors';
import { FlagQueueItem } from '../../core/models';

// 10.13 The fraud and document flag queue. A flag sends an application to a credit officer; it never declines one. The officer
// reads the consumer's own note, then clears the flag or confirms it, with a note that is kept in the audit log.
@Component({
  selector: 'app-flag-queue',
  imports: [DatePipe, FormsModule, RouterLink],
  template: `
    <div class="page">
      <div class="page-header"><h1>Fraud and document flags</h1><span class="sub">A flag is a question for a person. It never declines an application by itself.</span></div>
      <div role="alert">@if (error()) { <div class="alert error">{{ error() }}</div> }</div>
      <div role="status" aria-live="polite">@if (message()) { <div class="alert success">{{ message() }}</div> }</div>

      <div class="toolbar">
        <label class="check"><input type="checkbox" name="open" [ngModel]="openOnly()" (ngModelChange)="openOnly.set($event); load()" /> Open flags only</label>
      </div>

      @if (items().length === 0) { <div class="card empty">Nothing is waiting.</div> } @else {
        <div class="card table-wrap">
          <table class="table">
            <caption class="sr-only">Flags</caption>
            <thead><tr><th scope="col">Kind</th><th scope="col">Customer</th><th scope="col">Application</th><th scope="col">Reason</th><th scope="col">Customer's note</th><th scope="col">Status</th><th scope="col">Review</th></tr></thead>
            <tbody>
              @for (i of items(); track i.kind + i.id) {
                <tr>
                  <td>{{ i.kind }}<br /><span class="muted">{{ i.createdAt | date: 'short' }}</span></td>
                  <td><a routerLink="/support">{{ i.customer }}</a></td>
                  <td>@if (i.applicationId) { <a [routerLink]="['/applications', i.applicationId]">{{ i.applicationNumber }}</a> }</td>
                  <td><strong>{{ i.code }}</strong><br />{{ i.detail }}</td>
                  <td>{{ i.correctionNote ?? '-' }}</td>
                  <td><span class="badge" [class.warn]="i.status === 'Open'" [class.good]="i.status === 'Cleared'" [class.bad]="i.status === 'Confirmed'">{{ i.status }}</span>
                    @if (i.reviewNote) { <br /><span class="muted">{{ i.reviewedBy }}: {{ i.reviewNote }}</span> }</td>
                  <td>
                    @if (i.status === 'Open' && canReview()) {
                      <label [attr.for]="'n' + i.kind + i.id" class="sr-only">Note for {{ i.code }}</label>
                      <input [id]="'n' + i.kind + i.id" [name]="'n' + i.kind + i.id" [(ngModel)]="notes[i.kind + i.id]" placeholder="What you checked" />
                      <div class="row mt">
                        <button class="btn good sm" type="button" (click)="review(i, false)">Clear</button>
                        <button class="btn danger sm" type="button" (click)="review(i, true)">Confirm</button>
                      </div>
                    }
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      }
    </div>
  `,
})
export class FlagQueue implements OnInit {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthService);

  protected notes: Record<string, string> = {};
  protected readonly items = signal<FlagQueueItem[]>([]);
  protected readonly openOnly = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);

  ngOnInit(): void {
    this.load();
  }

  protected canReview(): boolean {
    return this.auth.hasRole('Administrator', 'CreditOfficer');
  }

  protected load(): void {
    this.api.getJson<FlagQueueItem[]>('fraud/flags', { openOnly: this.openOnly() }).subscribe({
      next: (r) => this.items.set(r),
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }

  protected review(item: FlagQueueItem, confirm: boolean): void {
    this.error.set(null);
    this.message.set(null);
    this.api.postJson(`fraud/flags/${item.id}/review`, { kind: item.kind, confirm, note: this.notes[item.kind + item.id] ?? '' }).subscribe({
      next: () => { this.message.set(confirm ? 'The flag is confirmed.' : 'The flag is cleared.'); this.load(); },
      error: (e: unknown) => this.error.set(apiError(e)),
    });
  }
}
