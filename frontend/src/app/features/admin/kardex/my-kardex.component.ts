import { Component } from '@angular/core';
import { KardexViewComponent } from './kardex-view.component';

/** Plan de control escolar, fase 8: autoservicio — el alumno consulta/descarga/envía el suyo. */
@Component({
  selector: 'shk-my-kardex',
  imports: [KardexViewComponent],
  templateUrl: './my-kardex.component.html',
  styleUrl: './my-kardex.component.css',
})
export class MyKardexComponent {}
