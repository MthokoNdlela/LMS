import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from './auth.service';

describe('AuthService.adopt', () => {
  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({ providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()] });
  });

  it('signs a new consumer in with the session the API returned', () => {
    const auth = TestBed.inject(AuthService);
    expect(auth.isAuthenticated()).toBe(false);

    auth.adopt({ token: 't', expiresAt: new Date(Date.now() + 60_000).toISOString(), username: 'sipho@example.com', role: 'Applicant' });

    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.role()).toBe('Applicant');
    expect(auth.isAdmin()).toBe(false);
    expect(auth.token()).toBe('t');
  });
});
