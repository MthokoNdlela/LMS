import { Injectable, inject, signal } from '@angular/core';
import { catchError, of } from 'rxjs';
import { Api } from './api';

// How many messages in the consumer's inbox have not been read, for the badge in the menu and the account page.
@Injectable({ providedIn: 'root' })
export class InboxState {
  private readonly api = inject(Api);
  readonly unread = signal(0);

  refresh(): void {
    this.api.getJson<{ unread: number }>('portal/inbox/unread-count').pipe(catchError(() => of({ unread: 0 }))).subscribe((r) => this.unread.set(r.unread));
  }

  reset(): void {
    this.unread.set(0);
  }
}
