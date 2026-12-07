from fastapi import FastAPI
import joblib
from pydantic import BaseModel
from sentence_transformers import SentenceTransformer

app = FastAPI(title="HR Resume Classification ML Service")

embedder = SentenceTransformer("paraphrase-multilingual-MiniLM-L12-v2")
clf_department = joblib.load("clf_department.joblib")
clf_grade = joblib.load("clf_grade.joblib")
clf_employment = joblib.load("clf_employment_type.joblib")


class ResumeRequest(BaseModel):
  text: str


class ResumePrediction(BaseModel):
  department: str
  grade: str
  employment_type: str


@app.post("/classify", response_model=ResumePrediction)
def classify_resume(req: ResumeRequest):
  embedding = embedder.encode([req.text])
  return ResumePrediction(
      department=clf_department.predict(embedding)[0],
      grade=clf_grade.predict(embedding)[0],
      employment_type=clf_employment.predict(embedding)[0],
  )