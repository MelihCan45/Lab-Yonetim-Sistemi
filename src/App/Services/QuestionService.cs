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
                    QuestionText = reader.GetString(1),
                    Category = reader.GetString(2),
                    QuestionType = reader.GetString(3),
                    OptionA = reader.GetString(4),
                    OptionB = reader.GetString(5),
                    OptionC = reader.GetString(6),
                    OptionD = reader.GetString(7),
                    CorrectAnswer = reader.GetString(8)
                });
            }

            return list;
        }
    }
}