import { Component, ElementRef, HostListener, OnDestroy, afterNextRender, computed, inject, signal, viewChildren } from '@angular/core';
import { RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { CurriculumSubjectDto } from '../../../api/schema';

interface Grupo {
  numero: number;
  titulo: string;
  materias: CurriculumSubjectDto[];
}

/**
 * Catálogo de Materias portado 1:1 desde resources/views/programas.blade.php +
 * public/css/pages/programas.css del proyecto Laravel original (C:\laragon\www\shekinah).
 * Mismas secciones/ids/clases (#hero, #salto-rapido con chips + scroll-spy, .nota-info,
 * .grupo-materias/.materia-item con estado "Próximamente", #diplomado). A diferencia de planes.blade.php
 * (contenido estático), esta página sí consume el catálogo real de materias del backend
 * (/catalog/curriculum), agrupado por cuatrimestre tal como lo hacía el controlador de Laravel.
 */
@Component({
  selector: 'shk-catalog',
  imports: [RouterLink],
  templateUrl: './catalog.component.html',
  styleUrl: './catalog.component.css',
})
export class CatalogComponent implements OnDestroy {
  private readonly api = inject(ApiClient);
  private readonly secciones = viewChildren<ElementRef<HTMLElement>>('seccion');

  constructor() {
    // SEO fase 3 (prerendering, ver docs/Plan-SEO-Google-Search.md): antes esto vivía en
    // ngAfterViewInit + queueMicrotask, que SÍ corre durante el prerender de `ng build` — y
    // actualizarSeccionActiva() usa getBoundingClientRect(), que no existe en el DOM del servidor
    // (@angular/platform-server), así que tronaba el build de /programas. afterNextRender está
    // diseñado exactamente para esto: Angular garantiza que solo se ejecuta en el navegador, nunca
    // en el servidor/prerender.
    afterNextRender(() => this.actualizarSeccionActiva());
  }

  protected readonly subjects = toSignal(
    this.api.get<CurriculumSubjectDto[]>('/catalog/curriculum').pipe(catchError(() => of<CurriculumSubjectDto[]>([]))),
    { initialValue: [] as CurriculumSubjectDto[] },
  );

  protected readonly grupos = computed<Grupo[]>(() => {
    const porTermino = new Map<number, CurriculumSubjectDto[]>();
    for (const materia of this.subjects()) {
      if (materia.programType === 'Quarterly' && materia.termNumber !== null) {
        porTermino.set(materia.termNumber, [...(porTermino.get(materia.termNumber) ?? []), materia]);
      }
    }
    const titulos = ['Primer', 'Segundo', 'Tercer', 'Cuarto', 'Quinto', 'Sexto'];
    return [1, 2, 3, 4, 5, 6]
      .filter((numero) => porTermino.has(numero))
      .map((numero) => ({
        numero,
        titulo: `${titulos[numero - 1]} Cuatrimestre`,
        materias: porTermino.get(numero) ?? [],
      }));
  });

  protected readonly diplomadoMaterias = computed(() => this.subjects().filter((s) => s.programType === 'Diploma'));

  protected readonly seccionActiva = signal<string>('');

  ngOnDestroy(): void {}

  @HostListener('window:scroll')
  protected actualizarSeccionActiva(): void {
    const secciones = this.secciones();
    if (!secciones.length) return;
    let activa = '';
    for (const seccion of secciones) {
      const rect = seccion.nativeElement.getBoundingClientRect();
      if (rect.top <= 170) {
        activa = seccion.nativeElement.id;
      }
    }
    this.seccionActiva.set(activa || secciones[0]?.nativeElement.id || '');
  }
}
