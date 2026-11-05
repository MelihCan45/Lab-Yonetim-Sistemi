using System;
using System.Collections.Generic;
using System.IO;
using App.Models;

namespace App.Services
{
    public class LogService
    {
        private readonly string _logFilePath;

        public LogService()
        {
            string baseDir = AppContext.BaseDirectory;
            string logsDir = Path.Combine(baseDir, "logs");

            if (!Directory.Exists(logsDir))
            {
                Directory.CreateDirectory(logsDir);
            }

            _logFilePath = Path.Combine(logsDir, "sinav_loglari.txt");
            Console.WriteLine($">>> HEDEF LOG YOLU: {_logFilePath} <<<");
        }

        public void SinavGonderimKaydet(string ogrenciAdi, string sinavAdi, int alinanPuan)
        {
            string zaman = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            string logSatiri = $"[{zaman}] Ogrenci: {ogrenciAdi} | Sinav: {sinavAdi} | Puan: {alinanPuan}";

            try
            {
                File.AppendAllLines(_logFilePath, new[] { logSatiri });
                Console.WriteLine($">>> LOG DOSYAYA YAZILDI: {logSatiri} <<<");
            }
            catch (Exception ex)
            {
                Console.WriteLine($">>> LOG YAZMA HATASI: {ex.Message} <<<");
            }
        }

        public List<string> LoglariGetir()
        {
            if (!File.Exists(_logFilePath))
            {
                return new List<string>();
            }

            try
            {
                return new List<string>(File.ReadAllLines(_logFilePath));
            }
            catch
            {
                return new List<string>();
            }
        }

        public List<ExamLog> FormatliLoglariGetir()
        {
            var liste = new List<ExamLog>();

            if (!File.Exists(_logFilePath))
            {
                return liste;
            }

            try
            {
                var satirlar = File.ReadAllLines(_logFilePath);

                foreach (var satir in satirlar)
                {
                    if (string.IsNullOrWhiteSpace(satir))
                    {
                        continue;
                    }

                    try
                    {
                        var parcalar = satir.Split('|');

                        if (parcalar.Length >= 3)
                        {
                            string zamanVeOgrenci = parcalar[0].Trim();
                            
                            int baslangic = zamanVeOgrenci.IndexOf('[');
                            int bitis = zamanVeOgrenci.IndexOf(']');
                            string zaman = "";

                            if (baslangic != -1 && bitis != -1 && bitis > baslangic)
                            {
                                string hamZaman = zamanVeOgrenci.Substring(baslangic + 1, bitis - baslangic - 1);

                                // Arkadaşının formatına (dd.MM.yyyy HH:mm) çevirme
                                if (DateTime.TryParse(hamZaman, out DateTime parsedDate))
                                {
                                    zaman = parsedDate.ToString("dd.MM.yyyy HH:mm");
                                }
                                else
                                {
                                    zaman = hamZaman;
                                }
                            }

                            string ogrenci = "";
                            int ogrIndex = zamanVeOgrenci.IndexOf("Ogrenci:");
                            if (ogrIndex != -1)
                            {
                                ogrenci = zamanVeOgrenci.Substring(ogrIndex + 8).Trim();
                            }

                            string sinav = parcalar[1].Replace("Sinav:", "").Trim();
                            string puanMetin = parcalar[2].Replace("Puan:", "").Trim();

                            int.TryParse(puanMetin, out int puan);

                            liste.Add(new ExamLog
                            {
                                TimeStamp = zaman,
                                StudentName = ogrenci,
                                ExamTitle = sinav,
                                Score = puan
                            });
                        }
                    }
                    catch
                    {
                        // Hatalı satır olursa atla
                    }
                }
            }
            catch
            {
                return new List<ExamLog>();
            }

            return liste;
        }
    }
}