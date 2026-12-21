import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { Api } from '../../core/api';
import { apiError, apiErrorFromBlob } from '../../core/errors';
import { LibraryItem, LibraryResponse, RequestResult, filenameFor } from '../../core/portal';
import { saveBlob } from '../journey/offer-flow';

// 10.9: every document in one place, each free to download. Downloads are print-friendly web pages, not PDFs, and the page says so.
@Component({
  selector: 'app-account-documents',
  imports: [DatePipe],
  template: `
    <div class="card">
      <h3>My documents</h3>
      <p>{{ formatNote() }}</p>
      <div aria-live="polite">
        @if (error()) { <div class="alert error" role="alert">{{ error() }}</div> }
        @if (message()) { <div class="alert success" role="status">{{ message() }}</div> }
      </div>

      @if (loading()) {
        <p class="muted">Loading your documents...</p>
      } @else if (items().length === 0) {
        <div class="empty">You have no documents yet.</div>
      } @else {
        <div class="table-wrap">
          <table class="table">
            <caption class="muted">Your quotation, agreement, statements, notices and receipts</caption>
            <thead><tr><th scope="col">Document</th><th scope="col">Kind</th><th scope="col">Date</th><th scope="col">Loan</th><th scope="col">Get it</th></tr></thead>
            <tbody>
              @for (d of items(); track d.key) {
                <tr>
                  <td>
                    {{ d.title }} <span class="muted">({{ d.reference }})</span>
                    @if (d.isCourtesyCopy) { <div><span class="badge warn">Courtesy copy</span> <span class="muted">{{ d.note }}</span></div> }
                  </td>
                  <td>{{ d.category }}</td>
                  <td>{{ d.date | date: 'mediumDate' }}</td>
                  <td>{{ d.loanNumber ?? '-' }}</td>
                  <td>
                    <button class="btn sm" type="button" [attr.aria-label]="'Download ' + d.title" (click)="download(d)">Download</button>
                    <button class="btn sm" type="button" [attr.aria-label]="'Send me a copy of ' + d.title" [disabled]="busy()" (click)="sendCopy(d)">Send me a copy</button>
                  </td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <p class="muted">You can download any document as often as you like, at no cost. We also send you one free copy of each document a year, by the way you chose to receive documents.</p>
      }
    </div>
  `,
  styles: `.btn { min-height: 44px; }`,
})
export class AccountDocuments {
  private readonly api = inject(Api);

  protected readonly loading = signal(true);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly message = signal<string | null>(null);
  protected readonly items = signal<LibraryItem[]>([]);
  protected readonly formatNote = signal('Downloads are print-friendly web pages (HTML), not PDF files. They are free of charge.');

  constructor() {
    this.api.getJson<LibraryResponse>('portal/documents').subscribe({
      next: (r) => { this.items.set(r.items); this.formatNote.set(r.formatNote); this.loading.set(false); },
      error: (e: unknown) => { this.error.set(apiError(e)); this.loading.set(false); },
    });
  }

  protected download(d: LibraryItem): void {
    this.error.set(null);
    this.api.getBlob(`portal/documents/${d.key}/download`).subscribe({
      next: (blob) => saveBlob(blob, filenameFor(d)),
      error: (e: unknown) => void apiErrorFromBlob(e).then((m) => this.error.set(m)),
    });
  }

  protected sendCopy(d: LibraryItem): void {
    this.busy.set(true);
    this.error.set(null);
    this.message.set(null);
    this.api.postJson<RequestResult>('portal/requests/copy', { documentKey: d.key }).subscribe({
      next: (r) => { this.busy.set(false); this.message.set(r.message); },
      error: (e: unknown) => { this.busy.set(false); this.error.set(apiError(e)); },
    });
  }
}
