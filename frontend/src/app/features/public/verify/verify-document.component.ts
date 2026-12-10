import { Component, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { DatePipe } from '@angular/common';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { of } from 'rxjs';
import { catchError, map, startWith, switchMap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { VerifyDocumentResponseDto } from '../../../api/schema';

type VerifyState =
  | { readonly kind: 'enter' }
  | { readonly kind: 'loading' }
  | { readonly kind: 'found'; readonly document: VerifyDocumentResponseDto }
  | { readonly kind: 'not-found'; readonly folio: string };

/**
 * Public verification page (ADR-023): it is what the QR printed on report cards, the official Kardex
 * and certificates opens. Shows only the minimum to validate the document (type, student, term,
 * issue date): never grades or contact data. ADR-036: restyled, and `/verificar` without a code
 * (footer link) asks for the code instead of calling the API.
 */
@Component({
  selector: 'shk-verify-document',
  imports: [DatePipe, RouterLink],
  templateUrl: './verify-document.component.html',
  styleUrl: './verify-document.component.css',
})
export class VerifyDocumentComponent {
  private readonly api = inject(ApiClient);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);

  protected readonly code = signal('');

  protected readonly state = toSignal(
    this.route.paramMap.pipe(
      map((params) => (params.get('folio') ?? '').trim()),
      switchMap((folio) =>
        !folio
          ? of<VerifyState>({ kind: 'enter' })
          : this.api.get<VerifyDocumentResponseDto>(`/public/documents/verify/${encodeURIComponent(folio)}`).pipe(
              map((document): VerifyState => ({ kind: 'found', document })),
              catchError(() => of<VerifyState>({ kind: 'not-found', folio })),
              startWith<VerifyState>({ kind: 'loading' }),
            ),
      ),
    ),
    { initialValue: { kind: 'loading' } as VerifyState },
  );

  protected onCodeInput(event: Event): void {
    this.code.set((event.target as HTMLInputElement).value);
  }

  protected verify(event: Event): void {
    event.preventDefault();
    const code = this.code().trim();
    if (code) void this.router.navigate(['/verificar', code]);
  }
}
