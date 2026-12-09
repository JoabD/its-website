import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { DatePipe } from '@angular/common';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { of } from 'rxjs';
import { catchError, map, startWith, switchMap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { VerifyDocumentResponseDto } from '../../../api/schema';
import { CardComponent } from '../../../shared/ui/card/card.component';

type VerifyState =
  | { readonly kind: 'loading' }
  | { readonly kind: 'found'; readonly document: VerifyDocumentResponseDto }
  | { readonly kind: 'not-found'; readonly folio: string };

/**
 * Página pública de verificación (ADR-023): es la que abre el código QR impreso en la boleta, el
 * Kardex oficial y la constancia. Solo muestra lo mínimo para validar el documento (tipo, alumno,
 * término, fecha de emisión): nunca calificaciones ni datos de contacto.
 */
@Component({
  selector: 'shk-verify-document',
  imports: [CardComponent, DatePipe, RouterLink],
  templateUrl: './verify-document.component.html',
  styleUrl: './verify-document.component.css',
})
export class VerifyDocumentComponent {
  private readonly api = inject(ApiClient);
  private readonly route = inject(ActivatedRoute);

  protected readonly state = toSignal(
    this.route.paramMap.pipe(
      map((params) => (params.get('folio') ?? '').trim()),
      switchMap((folio) =>
        this.api.get<VerifyDocumentResponseDto>(`/public/documents/verify/${encodeURIComponent(folio)}`).pipe(
          map((document): VerifyState => ({ kind: 'found', document })),
          catchError(() => of<VerifyState>({ kind: 'not-found', folio })),
          startWith<VerifyState>({ kind: 'loading' }),
        ),
      ),
    ),
    { initialValue: { kind: 'loading' } as VerifyState },
  );
}
