using System;

namespace App.Models
{
    public class ActiveStudentInfo
    {
        public string StudentName { get; set; } = string.Empty;
        public string Status { get; set; } = "Çevrimiçi";
        public string IpAddress { get; set; } = string.Empty;
        public DateTime LastSeen { get; set; } = DateTime.Now;
    }
}