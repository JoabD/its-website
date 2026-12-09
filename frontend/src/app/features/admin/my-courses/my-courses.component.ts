import { Component, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { StudentCourseRowDto } from '../../../api/schema';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { BadgeComponent } from '../../../shared/ui/badge/badge.component';
import { formatGrade } from '../../../domain/grades';

/** Vista del alumno sobre sus materias del periodo activo; grade null se muestra como "Sin calificar" (nunca 0). */
@Component({
  selector: 'shk-my-courses',
  imports: [CardComponent, BadgeComponent],
  templateUrl: './my-courses.component.html',
  styleUrl: './my-courses.component.css',
})
export class MyCoursesComponent {
  private readonly api = inject(ApiClient);

  protected readonly courses = toSignal(
    this.api.get<StudentCourseRowDto[]>('/students/me/courses').pipe(catchError(() => of<StudentCourseRowDto[]>([]))),
    { initialValue: [] as StudentCourseRowDto[] },
  );

  protected readonly grade = formatGrade;
}
