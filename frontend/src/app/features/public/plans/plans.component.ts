import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

/**
 * Planes de Estudio portada 1:1 desde resources/views/planes.blade.php + public/css/pages/planes.css
 * del proyecto Laravel original (C:\laragon\www\shekinah). Mismas secciones/ids/clases (#hero,
 * #stats/.stats-grid, #malla/.planes-grid/.plan-card, #diplomado/.diplomado-lista) y los mismos
 * textos de la malla curricular (contenido estático en el Blade original, no viene de una API).
 * El link "Descargar programas por materia" lleva al catálogo real (/programas), que sí consume
 * el catálogo de materias del backend.
 */
@Component({
  selector: 'shk-plans',
  imports: [RouterLink],
  templateUrl: './plans.component.html',
  styleUrl: './plans.component.css',
})
export class PlansComponent {
  protected readonly cuatrimestres = [
    { numero: '01', titulo: 'Primer Cuatrimestre', materias: ['Bibliología', 'Introducción a la Teología', 'Pentateuco', 'Historia Eclesiástica'] },
    { numero: '02', titulo: 'Segundo Cuatrimestre', materias: ['Homilética', 'Teología Sistemática II', 'Hermenéutica', 'Evangelios Sinópticos'] },
    { numero: '03', titulo: 'Tercer Cuatrimestre', materias: ['Teología Sistemática', 'Sermón Expositivo', 'Hechos de los Apóstoles', 'Liderazgo'] },
    { numero: '04', titulo: 'Cuarto Cuatrimestre', materias: ['Teología Sistemática IV', 'Escatología', 'Epístolas Paulinas', 'Libros Sapienciales'] },
    { numero: '05', titulo: 'Quinto Cuatrimestre', materias: ['Ejercicios ministeriales', 'Teología Sistemática V', 'Evangelismo', 'Libros Históricos'] },
    { numero: '06', titulo: 'Sexto Cuatrimestre', materias: ['Evangelio de Juan', 'Apologética', 'Consejería pastoral', 'Ética ministerial'] },
  ];

  protected readonly diplomadoMaterias = ['Eclesiología', 'Apocalipsis', 'Neumatología', 'Administración pastoral'];
}
