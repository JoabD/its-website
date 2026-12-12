import { CurriculumSubjectDto } from '../../../api/schema';
import { groupSubjects, normalizeText } from './catalog.component';

function subject(partial: Partial<CurriculumSubjectDto> & Pick<CurriculumSubjectDto, 'id' | 'name'>): CurriculumSubjectDto {
  return {
    code: partial.id,
    programType: 'Quarterly',
    termNumber: 1,
    displayOrder: 0,
    hasSyllabus: false,
    syllabusPdfUrl: null,
    plan: 'Quarterly' as CurriculumSubjectDto['plan'],
    ...partial,
  };
}

describe('catalog groupSubjects (ADR-036)', () => {
  const subjects: CurriculumSubjectDto[] = [
    subject({ id: 'b', name: 'Pentateuco', termNumber: 1, displayOrder: 2, hasSyllabus: true, syllabusPdfUrl: '/p.pdf' }),
    subject({ id: 'a', name: 'Bibliología', termNumber: 1, displayOrder: 1 }),
    subject({ id: 'c', name: 'Hermenéutica', termNumber: 2, displayOrder: 1 }),
    subject({ id: 'd', name: 'Eclesiología', programType: 'Diploma', termNumber: null, displayOrder: 1, hasSyllabus: true, syllabusPdfUrl: '/e.pdf' }),
  ];

  it('groups by term in display order, diploma last', () => {
    const groups = groupSubjects(subjects, 'all', '', false);
    expect(groups.map((g) => g.key)).toEqual(['cuatrimestre-1', 'cuatrimestre-2', 'diplomado']);
    expect(groups[0]!.subjects.map((s) => s.name)).toEqual(['Bibliología', 'Pentateuco']);
    expect(groups[2]!.isDiploma).toBe(true);
  });

  it('filters by stage', () => {
    expect(groupSubjects(subjects, 2, '', false).map((g) => g.key)).toEqual(['cuatrimestre-2']);
    expect(groupSubjects(subjects, 'diploma', '', false).map((g) => g.key)).toEqual(['diplomado']);
  });

  it('searches by name ignoring accents and case', () => {
    const groups = groupSubjects(subjects, 'all', 'HERMENEUTICA', false);
    expect(groups.flatMap((g) => g.subjects.map((s) => s.id))).toEqual(['c']);
    expect(normalizeText('Teología ')).toBe('teologia');
  });

  it('excludes Semester-plan subjects so the same name never appears twice (ADR-041)', () => {
    const withSemester = [
      ...subjects,
      subject({ id: 's-b', name: 'Pentateuco', termNumber: 1, displayOrder: 3, plan: 'Semester' }),
    ];
    const groups = groupSubjects(withSemester, 'all', '', false);
    const firstTerm = groups[0]!.subjects.map((s) => s.name);
    expect(firstTerm).toEqual(['Bibliología', 'Pentateuco']);
    expect(groups.flatMap((g) => g.subjects.map((s) => s.id))).not.toContain('s-b');
  });

  it('keeps only subjects with a PDF and drops empty groups', () => {
    const groups = groupSubjects(subjects, 'all', '', true);
    expect(groups.flatMap((g) => g.subjects.map((s) => s.id))).toEqual(['b', 'd']);
    expect(groups.map((g) => g.key)).toEqual(['cuatrimestre-1', 'diplomado']);
  });
});
