using VirtualTeacher.Api.Lms;
using VirtualTeacher.Api.Tenancy;

public sealed class CourseOutlineGeneratorTests
{
    private readonly TemplateCourseOutlineGenerator _generator = new();

    [Fact]
    public void Generate_CreatesEditableChapterAndLessonDraftsFromSyllabusLines()
    {
        var result = _generator.Generate(
            "# 1. Algebra basics\n- Linear equations\n\n2) Graphs",
            "Grade 9 students");

        Assert.Equal(3, result.Count);
        Assert.Equal(new[] { "Algebra basics", "Linear equations", "Graphs" }, result.Select(x => x.Title));
        Assert.All(result, chapter =>
        {
            Assert.Single(chapter.Lessons);
            Assert.Equal(1, chapter.Lessons[0].Sequence);
            Assert.Equal(LessonContentTypes.Text, chapter.Lessons[0].ContentType);
            Assert.Contains("Grade 9 students", chapter.Lessons[0].Content);
            Assert.Contains("Teacher review", chapter.Lessons[0].Description);
        });
    }

    [Fact]
    public void Generate_RejectsEmptySyllabus()
    {
        Assert.Throws<ArgumentException>(() => _generator.Generate("  \n # \n ", null));
    }

    [Fact]
    public void Generate_RejectsMoreThanThirtyTopics()
    {
        var syllabus = string.Join("\n", Enumerable.Range(1, 31).Select(i => $"Topic {i}"));
        Assert.Throws<ArgumentException>(() => _generator.Generate(syllabus, null));
    }
}
