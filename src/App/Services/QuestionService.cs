using App.Database;
using App.Models;
using Microsoft.Data.Sqlite;
using System.Collections.Generic;

namespace App.Services
{
    public class QuestionService
    {
        public bool AddQuestion(Question question)
        {
            using var connection = DatabaseHelper.GetConnection();
            var command = connection.CreateCommand();

            command.CommandText = @"
                INSERT INTO Questions (QuestionText, Category, QuestionType, OptionA, OptionB, OptionC, OptionD, CorrectAnswer)
                VALUES ($text, $category, $type, $optA, $optB, $optC, $optD, $correct);
            ";

            command.Parameters.AddWithValue("$text", question.QuestionText);
            command.Parameters.AddWithValue("$category", question.Category);
            command.Parameters.AddWithValue("$type", question.QuestionType);
            command.Parameters.AddWithValue("$optA", question.OptionA);
            command.Parameters.AddWithValue("$optB", question.OptionB);
            command.Parameters.AddWithValue("$optC", question.OptionC);
            command.Parameters.AddWithValue("$optD", question.OptionD);
            command.Parameters.AddWithValue("$correct", question.CorrectAnswer);

            return command.ExecuteNonQuery() > 0;
        }

        public List<Question> GetAllQuestions()
        {
            var list = new List<Question>();
            using var connection = DatabaseHelper.GetConnection();
            var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, QuestionText, Category, QuestionType, OptionA, OptionB, OptionC, OptionD, CorrectAnswer FROM Questions";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new Question
                {
                    Id = reader.GetInt32(0),
                    QuestionText = reader.IsDBNull(1) ? "" : reader.GetString(1),
                    Category = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    QuestionType = reader.IsDBNull(3) ? "" : reader.GetString(3),
                    OptionA = reader.IsDBNull(4) ? "" : reader.GetString(4),
                    OptionB = reader.IsDBNull(5) ? "" : reader.GetString(5),
                    OptionC = reader.IsDBNull(6) ? "" : reader.GetString(6),
                    OptionD = reader.IsDBNull(7) ? "" : reader.GetString(7),
                    CorrectAnswer = reader.IsDBNull(8) ? "" : reader.GetString(8)
                });
            }

            return list;
        }

        public bool DeleteQuestion(int id)
        {
            using var connection = DatabaseHelper.GetConnection();
            var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Questions WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);

            return command.ExecuteNonQuery() > 0;
        }
    }
}